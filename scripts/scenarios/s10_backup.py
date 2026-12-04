import urllib.parse
import uuid
from scenario_support import ApiClient, ScenarioFailure

OPS = "http://localhost:5082"
MAX_PAGES = 20


def write_headers(key, if_match=None):
    headers = {"Idempotency-Key": key}
    if if_match is not None:
        headers["If-Match"] = f'"{if_match}"'
    return headers


def login(client, scenario, step):
    client.expect(scenario, step, "POST", "/auth/dev-login", {})
    session, _ = client.expect(scenario, f"{step}-session", "GET", "/ops/auth/me")
    operator_id = session.get("operator_id")
    if not isinstance(operator_id, str) or not operator_id.strip():
        raise ScenarioFailure(scenario, f"{step}-session", "Ops session did not return an operator_id")
    return operator_id


def require_independent_operator(scenario, requester_id, approver_id):
    if approver_id == requester_id:
        raise ScenarioFailure(scenario, "independent-operator",
            "harness only issued one Operator identity; distinct-operator approval is unsupported and S-10 cannot pretend to pass")


def error_code(payload):
    return payload.get("error", {}).get("code") if isinstance(payload, dict) else None


def paged_items(client, scenario, step, path, profile_id):
    items = []
    cursor = None
    snapshot_at = None
    matched_total = None
    for page in range(MAX_PAGES):
        query = {"profile_id": profile_id, "limit": "100"}
        if cursor:
            query["cursor"] = cursor
        envelope, _ = client.expect(scenario, f"{step}-{page + 1}", "GET", f"{path}?{urllib.parse.urlencode(query)}")
        if not isinstance(envelope, dict) or not isinstance(envelope.get("items"), list):
            raise ScenarioFailure(scenario, step, "job query did not return a paged envelope")
        if not isinstance(envelope.get("truncated"), bool) or not isinstance(envelope.get("snapshot_at"), str):
            raise ScenarioFailure(scenario, step, "job query omitted truncated or snapshot_at")
        if envelope.get("matched_total") is None:
            raise ScenarioFailure(scenario, step, "job query omitted matched_total")
        if snapshot_at is not None and envelope["snapshot_at"] != snapshot_at:
            raise ScenarioFailure(scenario, step, "job query snapshot changed while paging")
        snapshot_at = envelope["snapshot_at"]
        matched_total = envelope["matched_total"]
        items.extend(envelope["items"])
        cursor = envelope.get("next_cursor")
        if not envelope["truncated"]:
            if cursor:
                raise ScenarioFailure(scenario, step, "non-truncated page exposed a next cursor")
            return items, snapshot_at, matched_total
        if not cursor:
            raise ScenarioFailure(scenario, step, "truncated page omitted next_cursor")
    raise ScenarioFailure(scenario, step, f"job query exceeded {MAX_PAGES} pages")


def profile_components(profile):
    flags = [
        (profile.get("postgresFull"), "postgres"),
        (profile.get("postgresPitr"), "postgres_pitr"),
        (profile.get("rustFs"), "rustfs"),
        (profile.get("keyVault"), "keyvault"),
        (profile.get("offsite"), "offsite"),
        (profile.get("restoreDrills"), "restore_drills"),
    ]
    return ",".join(component for enabled, component in flags if enabled) or "none"


def select_backup_profile(scenario, profiles, step="load-backup-profile"):
    if not isinstance(profiles, list) or not profiles:
        raise ScenarioFailure(scenario, step, "no seeded backup profile is available")
    if not all(isinstance(item, dict) for item in profiles):
        raise ScenarioFailure(scenario, step, "seeded backup profile list contained an invalid entry")
    defaults = [item for item in profiles if item.get("id") == "default"]
    if len(defaults) == 1:
        return defaults[0]
    if len(defaults) > 1:
        raise ScenarioFailure(scenario, step, "backup profile selection is ambiguous: multiple profiles use id=default")
    if len(profiles) == 1:
        return profiles[0]
    raise ScenarioFailure(scenario, step,
        f"backup profile selection is ambiguous: found {len(profiles)} profiles without id=default")


def validate_local_backup_jobs(scenario, jobs):
    if not isinstance(jobs, list) or not jobs:
        raise ScenarioFailure(scenario, "run-backup", "backup run returned no jobs")
    shared_snapshot_at = None
    for index, job in enumerate(jobs):
        if not isinstance(job, dict):
            raise ScenarioFailure(scenario, "run-backup", "backup run returned an invalid job")
        snapshot_at = job.get("snapshotAt")
        if not isinstance(snapshot_at, str) or not snapshot_at.strip():
            raise ScenarioFailure(scenario, "run-backup", f"backup job {job.get('id', index)} omitted snapshotAt")
        if job.get("evidenceScope") != "local":
            raise ScenarioFailure(scenario, "run-backup",
                f"backup job {job.get('id', index)} did not expose local evidenceScope")
        if shared_snapshot_at is None:
            shared_snapshot_at = snapshot_at
        elif snapshot_at != shared_snapshot_at:
            raise ScenarioFailure(scenario, "run-backup", "backup jobs did not share one snapshotAt")
    return shared_snapshot_at


def require_unverified_rto(scenario, step, coverage):
    if not isinstance(coverage, dict):
        raise ScenarioFailure(scenario, step, "backup coverage response was invalid")
    if coverage.get("rtoStatus") != "unverified":
        raise ScenarioFailure(scenario, step, "manifest verification must not claim measured service RTO")
    if "effectiveRtoMinutes" not in coverage or coverage["effectiveRtoMinutes"] is not None:
        raise ScenarioFailure(scenario, step, "effectiveRtoMinutes must remain null without measured service restore evidence")
    if "lastVerifiedFullRestoreAt" not in coverage or coverage["lastVerifiedFullRestoreAt"] is not None:
        raise ScenarioFailure(scenario, step, "lastVerifiedFullRestoreAt must remain null without measured service restore evidence")


def require_coverage_before_drill(scenario, coverage, shared_snapshot_at):
    step = "coverage-before-drill"
    if not isinstance(coverage, dict):
        raise ScenarioFailure(scenario, step, "backup coverage response was invalid")
    effective_rpo = coverage.get("effectiveRpoMinutes")
    if (not isinstance(effective_rpo, int) or isinstance(effective_rpo, bool) or effective_rpo < 0
            or coverage.get("rpoStatus") != "measured"):
        raise ScenarioFailure(scenario, step, "backup coverage did not report measured RPO")
    if (coverage.get("lastSuccessfulAt") != shared_snapshot_at
            or coverage.get("lastSuccessfulSnapshotAt") != shared_snapshot_at):
        raise ScenarioFailure(scenario, step, "measured RPO was not derived from the shared backup snapshot")
    if (coverage.get("targetRpoMinutes") is None or coverage.get("targetRtoMinutes") is None
            or not coverage.get("snapshotAt")):
        raise ScenarioFailure(scenario, step, "coverage omitted targets or response snapshot evidence")
    require_unverified_rto(scenario, step, coverage)


def require_manifest_approval(scenario, verified, evidence_ref):
    step = "approve-restore"
    if not isinstance(verified, dict):
        raise ScenarioFailure(scenario, step, "restore approval response was invalid")
    if verified.get("status") != "Verified":
        raise ScenarioFailure(scenario, step, "two-person restore approval did not reach Verified")
    if verified.get("verificationMode") != "isolated-manifest":
        raise ScenarioFailure(scenario, step, "restore approval did not persist isolated-manifest verification")
    if verified.get("measurementStatus") != "not_measured":
        raise ScenarioFailure(scenario, step, "manifest verification must remain not_measured")
    if ("rpoActualMinutes" not in verified or verified["rpoActualMinutes"] is not None
            or "rtoActualMinutes" not in verified or verified["rtoActualMinutes"] is not None):
        raise ScenarioFailure(scenario, step, "manifest verification must persist null RPO/RTO actuals")
    if verified.get("evidenceRef") != evidence_ref:
        raise ScenarioFailure(scenario, step, "approval evidence reference was not persisted")
    if not isinstance(verified.get("evidenceSha256"), str) or not verified["evidenceSha256"].strip():
        raise ScenarioFailure(scenario, step, "approval evidence hash was not persisted")


def run():
    s = "S-10"
    ops = ApiClient(OPS, "operations")
    requester_id = login(ops, s, "ops-login")
    profiles, _ = ops.expect(s, "load-backup-profile", "GET", "/ops/backups")
    seeded = select_backup_profile(s, profiles)
    profile_id = seeded.get("id")
    current_version = seeded.get("version")
    if not isinstance(profile_id, str) or not profile_id.strip():
        raise ScenarioFailure(s, "load-backup-profile", "seeded backup profile omitted its id")
    if not isinstance(current_version, int) or isinstance(current_version, bool) or current_version < 1:
        raise ScenarioFailure(s, "load-backup-profile", "seeded backup profile omitted its current version")
    run_id = uuid.uuid4().hex
    profile = {
        **seeded,
        "deploymentId": seeded.get("deploymentId") or "local",
        "enabled": True, "retentionDays": 35,
        "postgresFull": False, "postgresPitr": False, "rustFs": True, "keyVault": False,
        "offsite": False, "restoreDrills": True, "schedule": "daily", "targetRef": "",
        "version": current_version
    }
    profile["components"] = profile_components(profile)
    validation, _ = ops.expect(s, "validate-backup", "POST", "/ops/backup-profile/validate", profile)
    if validation.get("valid") is not True or validation.get("issues") != []:
        raise ScenarioFailure(s, "validate-backup", f"backup profile validation failed: {validation}")
    saved, _ = ops.expect(s, "configure-backup", "PUT", "/ops/backup-profile", {
        "profile": profile, "expectedVersion": current_version, "reason": "S-10 versioned backup contract drill"
    }, headers=write_headers(f"s10-profile-{run_id}", current_version))
    if saved.get("version") != current_version + 1:
        raise ScenarioFailure(s, "configure-backup", "backup profile version did not increment")

    jobs, _ = ops.expect(s, "run-backup", "POST", "/ops/backups/run", {"profileId": profile_id},
        headers=write_headers(f"s10-run-{run_id}"))
    shared_snapshot_at = validate_local_backup_jobs(s, jobs)
    if any(job.get("status") != "Completed" for job in jobs):
        raise ScenarioFailure(s, "run-backup", f"backup jobs did not complete: {jobs}")
    paged_jobs, jobs_snapshot, jobs_total = paged_items(ops, s, "backup-jobs", "/ops/backup-jobs", profile_id)
    paged_ids = {job["id"] for job in paged_jobs}
    if not {job["id"] for job in jobs}.issubset(paged_ids) or jobs_total < len(jobs):
        raise ScenarioFailure(s, "backup-jobs", "paged backup query omitted completed jobs")

    coverage, _ = ops.expect(s, "coverage-before-drill", "GET", f"/ops/backup-coverage/{profile_id}")
    require_coverage_before_drill(s, coverage, shared_snapshot_at)

    backup_ids = [job["id"] for job in jobs]
    status, _, payload = ops.call("POST", "/ops/restores", {"backupIds": backup_ids, "scope": "Tenant"},
        headers=write_headers(f"s10-tenant-required-{run_id}"))
    if status != 400 or error_code(payload) != "TENANT_REQUIRED":
        raise ScenarioFailure(s, "tenant-required", f"Tenant restore without tenantId returned HTTP {status}", status, error_code(payload))

    tenants, _ = ops.expect(s, "tenant-scope-evidence", "GET", "/ops/tenants?limit=1")
    tenant_items = tenants.get("items", [])
    if tenant_items:
        status, _, payload = ops.call("POST", "/ops/restores", {
            "backupIds": backup_ids, "scope": "Tenant", "tenantId": tenant_items[0]["id"]
        }, headers=write_headers(f"s10-tenant-scope-{run_id}"))
        if status != 409 or error_code(payload) not in {"UNSUPPORTED_SCOPE", "TENANT_SCOPE_UNSUPPORTED"}:
            raise ScenarioFailure(s, "tenant-scope-evidence", f"deployment evidence was accepted for Tenant scope: HTTP {status}",
                status, error_code(payload))

    restore, _ = ops.expect(s, "request-restore", "POST", "/ops/restores", {
        "backupIds": backup_ids, "scope": "Full"
    }, headers=write_headers(f"s10-restore-{run_id}"))
    if restore.get("tenantId") is not None or restore.get("scope") != "Full":
        raise ScenarioFailure(s, "request-restore", "Full restore request carried tenant scope")
    paged_restores, restores_snapshot, restores_total = paged_items(ops, s, "restore-jobs", "/ops/restores", profile_id)
    if not any(item["id"] == restore["id"] for item in paged_restores) or restores_total < 1:
        raise ScenarioFailure(s, "restore-jobs", "paged restore query omitted the requested restore")

    evidence_ref = f"scenario://s10/{profile_id}/isolated-manifest"
    approval = {
        "resolution": "Manifest hashes verified in isolated local drill",
        "evidenceRef": evidence_ref,
        "verificationMode": "isolated-manifest"
    }
    status, _, payload = ops.call("POST", f"/ops/restores/{restore['id']}/approve", approval,
        headers=write_headers(f"s10-self-approval-{run_id}"))
    if status != 409 or error_code(payload) != "SELF_APPROVAL_FORBIDDEN":
        raise ScenarioFailure(s, "self-approval", f"self-approved restore returned HTTP {status}", status, error_code(payload))

    approver = ApiClient(OPS, "operations-approver")
    approver_id = login(approver, s, "independent-operator-login")
    require_independent_operator(s, requester_id, approver_id)
    verified, _ = approver.expect(s, "approve-restore", "POST", f"/ops/restores/{restore['id']}/approve", approval,
        headers=write_headers(f"s10-approval-{run_id}"))
    require_manifest_approval(s, verified, evidence_ref)
    coverage, _ = ops.expect(s, "coverage-after-drill", "GET", f"/ops/backup-coverage/{profile_id}")
    require_unverified_rto(s, "coverage-after-drill", coverage)
    return {
        "profileVersion": saved["version"], "backupJobIds": backup_ids, "restoreId": restore["id"],
        "jobsSnapshotAt": jobs_snapshot, "restoresSnapshotAt": restores_snapshot,
        "approvalEvidenceRef": verified["evidenceRef"], "approvalEvidenceSha256": verified["evidenceSha256"]
    }
