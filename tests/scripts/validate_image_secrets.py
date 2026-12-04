#!/usr/bin/env python3
import argparse
import codecs
import subprocess
import tarfile


FORBIDDEN_CREDENTIALS = {
    "development-postgres-password": b"regent_dev_only",
    "test-postgres-password": b"regent_test_only",
    "development-rustfs-password": b"rustfs_dev_only",
}
PRIVATE_KEY_MARKERS = {
    "private-key": b"BEGIN PRIVATE KEY",
    "rsa-private-key": b"BEGIN RSA PRIVATE KEY",
    "openssh-private-key": b"BEGIN OPENSSH PRIVATE KEY",
}


def invoke(command: list[str]) -> subprocess.CompletedProcess:
    return subprocess.run(command, text=True, capture_output=True, check=False)


def scan_bytes(payload: bytes, source: str, findings: set[tuple[str, str]], markers: dict[str, bytes]) -> None:
    for label, value in markers.items():
        if value in payload:
            findings.add((source, label))


def scan_image(image: str) -> set[tuple[str, str]]:
    findings: set[tuple[str, str]] = set()
    inspected = invoke(["docker", "image", "inspect", image])
    if inspected.returncode != 0:
        raise AssertionError(f"Could not inspect {image}")
    config = inspected.stdout.encode("utf-8")
    scan_bytes(config, "image-config", findings, FORBIDDEN_CREDENTIALS)
    scan_bytes(config, "image-config", findings, PRIVATE_KEY_MARKERS)

    created = invoke(["docker", "create", "--network", "none", image])
    if created.returncode != 0:
        raise AssertionError(f"Could not create a scan container for {image}")
    container = created.stdout.strip()
    try:
        exported = subprocess.Popen(
            ["docker", "export", container],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        )
        assert exported.stdout is not None
        overlap = max(len(value) for value in FORBIDDEN_CREDENTIALS.values()) - 1
        private_overlap = max(len(value) for value in PRIVATE_KEY_MARKERS.values()) - 1
        with tarfile.open(fileobj=exported.stdout, mode="r|*") as archive:
            for member in archive:
                if not member.isfile():
                    continue
                extracted = archive.extractfile(member)
                if extracted is None:
                    continue
                tail = b""
                text_tail = b""
                binary = False
                decoder = codecs.getincrementaldecoder("utf-8")()
                member_findings: set[tuple[str, str]] = set()
                private_candidates: set[tuple[str, str]] = set()
                while chunk := extracted.read(1024 * 1024):
                    payload = tail + chunk
                    scan_bytes(payload, member.name, member_findings, FORBIDDEN_CREDENTIALS)
                    tail = payload[-overlap:] if overlap else b""
                    if binary:
                        continue
                    if b"\0" in chunk:
                        binary = True
                        private_candidates.clear()
                        continue
                    try:
                        decoder.decode(chunk)
                    except UnicodeDecodeError:
                        binary = True
                        private_candidates.clear()
                        continue
                    text_payload = text_tail + chunk
                    scan_bytes(text_payload, member.name, private_candidates, PRIVATE_KEY_MARKERS)
                    text_tail = text_payload[-private_overlap:] if private_overlap else b""
                if not binary:
                    try:
                        decoder.decode(b"", final=True)
                    except UnicodeDecodeError:
                        private_candidates.clear()
                    else:
                        member_findings.update(private_candidates)
                findings.update(member_findings)
        exported.stdout.close()
        stderr = exported.stderr.read().decode("utf-8", errors="replace") if exported.stderr else ""
        if exported.wait() != 0:
            raise AssertionError(f"Could not export {image}: {stderr}")
    finally:
        invoke(["docker", "rm", "--force", container])
    return findings


def main() -> None:
    parser = argparse.ArgumentParser(description="Scan built image content for shipped development credentials.")
    parser.add_argument("--image", action="append", required=True)
    args = parser.parse_args()
    failed = False
    for image in args.image:
        findings = scan_image(image)
        if findings:
            failed = True
            print(f"FAIL: {image} contains forbidden material")
            for path, label in sorted(findings):
                print(f"- {path}: {label}")
        else:
            print(f"PASS: {image} contains no known development credentials or private keys")
    raise SystemExit(1 if failed else 0)


if __name__ == "__main__":
    main()
