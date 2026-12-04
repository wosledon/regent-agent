#!/usr/bin/env python3
import argparse
from contextlib import contextmanager
import http.client
import json
from pathlib import Path
import subprocess
import tempfile
import time
import uuid

ROOT = Path(__file__).resolve().parents[2]
DEFAULT_IMAGE = "nginx:1.27-alpine@sha256:65645c7bb6a0661892a8b03b89d0743208a18dd2f3f17a54ef4b76fb8e2f2a10"
TEMPLATES = {
    "deploy/nginx-spa.conf": (ROOT / "deploy/nginx-spa.conf").read_text(encoding="utf-8"),
    "deploy/nginx-ops-spa.conf": (ROOT / "deploy/nginx-ops-spa.conf").read_text(encoding="utf-8"),
}
SAFE_TOKEN = "proxy-contract-test_only.123+=/~-"
CUSTOM_ENTRYPOINT = "/usr/local/bin/regent-nginx-entrypoint"
DEFAULT_COMMAND = ["nginx", "-g", "daemon off;"]
TEMPLATE_PATH = "/etc/nginx/templates/default.conf.template"
ENVSUBST_FILTER = "^REGENT_TELEMETRY_INGEST_TOKEN$"


def invoke(command: list[str], *, env: dict[str, str] | None = None) -> subprocess.CompletedProcess:
    return subprocess.run(command, text=True, capture_output=True, env=env, check=False)


def run(command: list[str], *, env: dict[str, str] | None = None) -> None:
    result = invoke(command, env=env)
    if result.returncode != 0:
        raise AssertionError(
            f"Command failed ({result.returncode}): {' '.join(command)}\n{result.stdout}{result.stderr}"
        )


def http_request(port: int, method: str, path: str, *, body: bytes | None = None,
                 headers: dict[str, str] | None = None) -> tuple[int, list[tuple[str, str]]]:
    connection = http.client.HTTPConnection("127.0.0.1", port, timeout=5)
    try:
        connection.request(method, path, body=body, headers=headers or {})
        response = connection.getresponse()
        response.read()
        return response.status, response.getheaders()
    finally:
        connection.close()


def wait_for_runtime_port(name: str) -> int:
    for _ in range(50):
        published = invoke(["docker", "port", name, "80/tcp"])
        if published.returncode == 0 and published.stdout.strip():
            port = int(published.stdout.strip().rsplit(":", 1)[1])
            try:
                status, _ = http_request(port, "GET", "/")
                if status < 500:
                    return port
            except (OSError, http.client.HTTPException):
                pass
        time.sleep(0.1)
    raise AssertionError(f"{name} did not expose a ready nginx runtime")


def assert_retry_after(headers: list[tuple[str, str]], expected: str = "1") -> None:
    values = [value for name, value in headers if name.lower() == "retry-after"]
    if values != [expected]:
        raise AssertionError(f"Expected one Retry-After: {expected} header, got {values!r}")


@contextmanager
def stub_operations_upstream(image: str):
    network = f"regent-nginx-runtime-{uuid.uuid4().hex}"
    upstream = f"{network}-operations"
    run(["docker", "network", "create", network])
    started = False
    try:
        config = (
            "printf '%s\\n' 'events {}' "
            "'http { server { listen 8080; location / { "
            "if ($http_x_test_upstream_rate_limit = \"1\") { "
            "add_header Retry-After 60 always; return 429; } return 204; } } }' "
            "> /tmp/operations.conf; "
            "exec nginx -c /tmp/operations.conf -g 'daemon off;'"
        )
        result = invoke([
            "docker", "run", "-d", "--name", upstream, "--network", network,
            "--network-alias", "operations", "--entrypoint", "/bin/sh", image, "-c", config,
        ])
        if result.returncode != 0:
            raise AssertionError(f"Could not start stub Operations upstream:\n{result.stdout}{result.stderr}")
        started = True
        yield network
    finally:
        if started:
            invoke(["docker", "stop", "--time", "5", upstream])
            invoke(["docker", "rm", "--force", upstream])
        invoke(["docker", "network", "rm", network])


def validate_runtime_edge_headers(name: str) -> None:
    port = wait_for_runtime_port(name)
    status, headers = http_request(
        port,
        "POST",
        "/telemetry/",
        body=b"x" * (1024 * 1024 + 1),
        headers={"Content-Type": "application/json"},
    )
    if status != 413:
        raise AssertionError(f"Expected nginx 413 for an oversized telemetry body, got {status}")
    assert_retry_after(headers)

    status, headers = http_request(
        port, "GET", "/telemetry/", headers={"X-Test-Upstream-Rate-Limit": "1"})
    if status != 429:
        raise AssertionError(f"Expected upstream 429 from the stub Operations service, got {status}")
    assert_retry_after(headers, "60")

    for _ in range(30):
        status, headers = http_request(port, "GET", "/telemetry/")
        if status == 429:
            assert_retry_after(headers)
            print(f"PASS: {name} preserves upstream Retry-After and sets it on nginx 413/429 responses")
            return
    raise AssertionError(f"{name} did not produce a nginx 429 response")


def image_run(image: str, token: str, *command: str) -> subprocess.CompletedProcess:
    return invoke([
        "docker", "run", "--rm", "--network", "none",
        "--env", f"REGENT_TELEMETRY_INGEST_TOKEN={token}",
        image, *command,
    ])


def installed_template(image: str) -> str | None:
    result = invoke([
        "docker", "run", "--rm", "--network", "none",
        "--entrypoint", "/bin/cat", image, TEMPLATE_PATH,
    ])
    if result.returncode != 0:
        return None
    for name, content in TEMPLATES.items():
        if result.stdout == content:
            return name
    raise AssertionError(f"{image} contains an unexpected nginx telemetry template")


def validate_default_command_and_startup(image: str) -> None:
    command = invoke([
        "docker", "image", "inspect", image, "--format", "{{json .Config.Cmd}}",
    ])
    if command.returncode != 0 or json.loads(command.stdout) != DEFAULT_COMMAND:
        raise AssertionError(f"{image} does not default to nginx in the foreground")

    name = f"regent-nginx-default-{uuid.uuid4().hex}"
    started = False
    with stub_operations_upstream(image) as network:
        try:
            result = invoke([
                "docker", "run", "-d", "--name", name, "--network", network,
                "-p", "127.0.0.1::80", image,
            ])
            if result.returncode != 0:
                raise AssertionError(f"{image} did not start without an explicit command")
            started = True
            for _ in range(50):
                state = invoke(["docker", "inspect", "--format", "{{.State.Running}}", name])
                if state.returncode == 0 and state.stdout.strip() == "true":
                    break
                time.sleep(0.1)
            else:
                raise AssertionError(f"{image} did not stay running without an explicit command")
            time.sleep(1)
            state = invoke(["docker", "inspect", "--format", "{{.State.Running}}", name])
            if state.returncode != 0 or state.stdout.strip() != "true":
                raise AssertionError(f"{image} exited after starting without an explicit command")
            validate_runtime_edge_headers(name)
        finally:
            if started:
                invoke(["docker", "stop", "--time", "5", name])
                invoke(["docker", "rm", "--force", name])
    print(f"PASS: {image} starts nginx by default, stays running, and sets edge Retry-After headers")


def validate_image_contract(image: str) -> None:
    entrypoint = invoke([
        "docker", "image", "inspect", image, "--format", "{{json .Config.Entrypoint}}",
    ])
    if entrypoint.returncode != 0 or json.loads(entrypoint.stdout) != [CUSTOM_ENTRYPOINT]:
        raise AssertionError(f"{image} does not use the custom Regent nginx entrypoint")
    environment = invoke([
        "docker", "image", "inspect", image, "--format", "{{json .Config.Env}}",
    ])
    if environment.returncode != 0 or f"NGINX_ENVSUBST_FILTER={ENVSUBST_FILTER}" not in json.loads(environment.stdout):
        raise AssertionError(f"{image} does not restrict nginx envsubst to the telemetry token")


def validate_built_image(image: str, template: str) -> None:
    validate_image_contract(image)
    validate_default_command_and_startup(image)
    for token in ("", SAFE_TOKEN):
        result = image_run(image, token, "nginx", "-t")
        if result.returncode != 0:
            raise AssertionError(f"Built image rejected {template}:\n{result.stdout}{result.stderr}")
        if f"Running envsubst on {TEMPLATE_PATH} to /etc/nginx/conf.d/default.conf" not in result.stdout:
            raise AssertionError(f"{image} did not render its packaged nginx template")

    for token in ("", SAFE_TOKEN):
        rendered = image_run(image, token, "nginx", "-T")
        if rendered.returncode != 0:
            raise AssertionError(f"Built image failed nginx -T:\n{rendered.stdout}{rendered.stderr}")
        expected = f'proxy_set_header X-Regent-Telemetry-Key "{token}";'
        if expected not in rendered.stdout:
            raise AssertionError(f"{image} did not render the telemetry token into {template}")

    for token in ("unsafe;token", "a" * 257):
        rejected = image_run(image, token, "nginx", "-t")
        if rejected.returncode == 0:
            raise AssertionError("Built image entrypoint accepted an unsafe token")
    print(f"PASS: {image} uses the custom entrypoint and packaged {template}")


def validate_rendered_template(image: str, template: str, token: str) -> None:
    rendered = TEMPLATES[template].replace("${REGENT_TELEMETRY_INGEST_TOKEN}", token)
    with tempfile.TemporaryDirectory(prefix="regent-nginx-") as directory:
        validation = Path(directory)
        (validation / "limits.conf").write_text(
            (ROOT / "deploy/nginx-telemetry-limits.conf").read_text(encoding="utf-8"),
            encoding="utf-8",
        )
        (validation / "default.conf").write_text(rendered, encoding="utf-8")
        (validation / "nginx.conf").write_text(
            """worker_processes 1;
pid /tmp/regent-nginx-validation.pid;
error_log stderr;
events { worker_connections 16; }
http {
    include /etc/nginx/mime.types;
    access_log off;
    include /validation/limits.conf;
    include /validation/default.conf;
}
""",
            encoding="utf-8",
        )
        run([
            "docker", "run", "--rm", "--network", "none",
            "--mount", f"type=bind,source={validation},target=/validation,readonly",
            image, "nginx", "-t", "-c", "/validation/nginx.conf",
        ])
        name = f"regent-nginx-runtime-{uuid.uuid4().hex}"
        started = False
        with stub_operations_upstream(image) as network:
            try:
                result = invoke([
                    "docker", "run", "-d", "--name", name, "--network", network,
                    "-p", "127.0.0.1::80",
                    "--mount", f"type=bind,source={validation},target=/validation,readonly",
                    image, "nginx", "-c", "/validation/nginx.conf", "-g", "daemon off;",
                ])
                if result.returncode != 0:
                    raise AssertionError(f"{image} did not start rendered {template}:\n{result.stdout}{result.stderr}")
                started = True
                validate_runtime_edge_headers(name)
            finally:
                if started:
                    invoke(["docker", "stop", "--time", "5", name])
                    invoke(["docker", "rm", "--force", name])
    print(f"PASS: {template} nginx -t with {'empty' if not token else 'non-empty'} token")


def validate_entrypoint(image: str, token: str, expected_success: bool) -> None:
    result = invoke([
        "docker", "run", "--rm", "--network", "none",
        "--mount", f"type=bind,source={ROOT / 'deploy/nginx-entrypoint.sh'},target=/validation/entrypoint.sh,readonly",
        "--env", f"REGENT_TELEMETRY_INGEST_TOKEN={token}",
        "--entrypoint", "/bin/sh", image, "/validation/entrypoint.sh", "nginx", "-t",
    ])
    if expected_success and result.returncode != 0:
        raise AssertionError(f"Entrypoint rejected safe token:\n{result.stdout}{result.stderr}")
    if not expected_success and result.returncode == 0:
        raise AssertionError("Entrypoint accepted an unsafe token")
    print(f"PASS: nginx entrypoint {'accepts' if expected_success else 'rejects'} token case")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--image", default=DEFAULT_IMAGE)
    args = parser.parse_args()
    template = installed_template(args.image)
    if template:
        validate_built_image(args.image, template)
        return
    if args.image != DEFAULT_IMAGE:
        raise AssertionError(f"{args.image} does not contain a Regent nginx template")
    for name in TEMPLATES:
        validate_rendered_template(args.image, name, "")
        validate_rendered_template(args.image, name, SAFE_TOKEN)
    validate_entrypoint(args.image, "", True)
    validate_entrypoint(args.image, SAFE_TOKEN, True)
    validate_entrypoint(args.image, "unsafe;token", False)
    validate_entrypoint(args.image, "a" * 257, False)


if __name__ == "__main__":
    main()
