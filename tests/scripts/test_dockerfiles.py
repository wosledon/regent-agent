from pathlib import Path
import re
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
FRONTEND_DOCKERFILE = ROOT / "deploy/Dockerfile.frontend"
BACKEND_DOCKERFILE = ROOT / "deploy/Dockerfile.backend"
NGINX_VALIDATOR = ROOT / "tests/nginx/validate_telemetry_templates.py"


class DockerfileTests(unittest.TestCase):
    def test_every_base_image_is_pinned_by_digest(self):
        for path in (FRONTEND_DOCKERFILE, BACKEND_DOCKERFILE):
            for line in path.read_text(encoding="utf-8").splitlines():
                if not line.startswith("FROM "):
                    continue
                with self.subTest(dockerfile=path.name, line=line):
                    self.assertRegex(line, r"@sha256:[0-9a-f]{64}(?:\s+AS\s+\w+)?$")

    def test_build_arguments_are_non_secret_and_explicit(self):
        allowed = {
            FRONTEND_DOCKERFILE: {"APP", "HTML_DIR", "NGINX_CONF"},
            BACKEND_DOCKERFILE: {"PROJECT"},
        }
        for path, expected in allowed.items():
            arguments = set(re.findall(r"^ARG\s+([A-Za-z_][A-Za-z0-9_]*)", path.read_text(encoding="utf-8"), re.M))
            with self.subTest(dockerfile=path.name):
                self.assertEqual(expected, arguments)

    def test_frontend_nginx_digest_matches_runtime_validator(self):
        dockerfile = FRONTEND_DOCKERFILE.read_text(encoding="utf-8")
        validator = NGINX_VALIDATOR.read_text(encoding="utf-8")
        match = re.search(r"^FROM\s+(nginx:[^\s]+)", dockerfile, re.M)
        self.assertIsNotNone(match)
        self.assertIn(f'DEFAULT_IMAGE = "{match.group(1)}"', validator)

    def test_frontend_packages_the_real_entrypoint_and_template(self):
        dockerfile = FRONTEND_DOCKERFILE.read_text(encoding="utf-8")
        self.assertIn('ENV NGINX_ENVSUBST_FILTER="^REGENT_TELEMETRY_INGEST_TOKEN$"', dockerfile)
        self.assertIn("COPY ${NGINX_CONF} /etc/nginx/templates/default.conf.template", dockerfile)
        self.assertIn("COPY deploy/nginx-entrypoint.sh /usr/local/bin/regent-nginx-entrypoint", dockerfile)
        self.assertIn('ENTRYPOINT ["/usr/local/bin/regent-nginx-entrypoint"]', dockerfile)
        self.assertIn('CMD ["nginx", "-g", "daemon off;"]', dockerfile)

    def test_backend_publishes_release_without_copying_runtime_secrets(self):
        dockerfile = BACKEND_DOCKERFILE.read_text(encoding="utf-8")
        self.assertIn("dotnet publish", dockerfile)
        self.assertIn("-c Release", dockerfile)
        self.assertNotIn("COPY . ", dockerfile)
        self.assertNotIn(".env", dockerfile)

    def test_dockerignore_excludes_environment_and_runtime_data(self):
        patterns = set((ROOT / ".dockerignore").read_text(encoding="utf-8").splitlines())
        self.assertTrue({".env", ".env.*", "**/.env", "**/.env.*", "compose*.yaml", "backups/", "data/"}.issubset(patterns))

    def test_dockerignore_recursively_excludes_nested_env_canaries(self):
        canary = "REGENT_DOCKERIGNORE_CANARY=must-not-enter-image"
        with tempfile.TemporaryDirectory(prefix=".dockerignore-canary-", dir=ROOT) as directory:
            root = Path(directory)
            nested = root / "nested" / "deeper"
            nested.mkdir(parents=True)
            paths = (root / ".env", root / ".env.production", nested / ".env", nested / ".env.local")
            for path in paths:
                path.write_text(canary + "\n", encoding="utf-8")
            for path in paths:
                with self.subTest(path=path.relative_to(ROOT)):
                    dockerfile = f"FROM scratch\nCOPY {path.relative_to(ROOT).as_posix()} /canary\n"
                    result = subprocess.run(
                        ["docker", "build", "--file", "-", "."],
                        cwd=ROOT,
                        input=dockerfile,
                        text=True,
                        capture_output=True,
                        check=False,
                    )
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn("not found", (result.stdout + result.stderr).lower())
                    self.assertNotIn(canary, result.stdout + result.stderr)

    def test_shipped_appsettings_do_not_contain_development_postgres_password(self):
        for path in (ROOT / "src").glob("**/appsettings*.json"):
            if "bin" in path.parts or "obj" in path.parts:
                continue
            with self.subTest(path=path.relative_to(ROOT)):
                self.assertNotIn("regent_dev_only", path.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
