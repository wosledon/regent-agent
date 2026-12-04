import unittest
from unittest.mock import patch
from scenarios import s10_backup
from scenario_support import ScenarioFailure


class FakeClient:
    def __init__(self, pages):
        self.pages = iter(pages)

    def expect(self, scenario, step, method, path, body=None, status=200, headers=None):
        return next(self.pages), {}


class ScriptedClient:
    def __init__(self, expectations, calls=()):
        self.expectations = iter(expectations)
        self.calls = iter(calls)
        self.expect_calls = []
        self.call_calls = []

    def expect(self, scenario, step, method, path, body=None, status=200, headers=None):
        self.expect_calls.append((scenario, step, method, path, body, headers))
        try:
            return next(self.expectations), {}
        except StopIteration as error:
            raise AssertionError(f"Unexpected expect: {step} {method} {path}") from error

    def call(self, method, path, body=None, headers=None, raw=False):
        self.call_calls.append((method, path, body, headers))
        try:
            return next(self.calls)
        except StopIteration as error:
            raise AssertionError(f"Unexpected call: {method} {path}") from error


SHARED_SNAPSHOT_AT = "2026-11-28T10:00:00Z"
COVERAGE_SNAPSHOT_AT = "2026-11-28T10:01:00Z"
EVIDENCE_REF = "scenario://s10/default/isolated-manifest"


def seeded_profile(profile_id="default", version=3):
    return {
        "id": profile_id, "deploymentId": "local", "enabled": False, "components": "none",
        "retentionDays": 0, "postgresFull": False, "postgresPitr": False, "rustFs": False,
        "keyVault": False, "offsite": False, "restoreDrills": False,
        "schedule": "daily", "targetRef": "", "version": version
    }


def backup_coverage():
    return {
        "effectiveRpoMinutes": 5, "rpoStatus": "measured", "rtoStatus": "unverified",
        "effectiveRtoMinutes": None, "lastSuccessfulAt": SHARED_SNAPSHOT_AT,
        "lastSuccessfulSnapshotAt": SHARED_SNAPSHOT_AT, "lastVerifiedFullRestoreAt": None,
        "targetRpoMinutes": 15, "targetRtoMinutes": 120, "snapshotAt": COVERAGE_SNAPSHOT_AT,
        "evidenceScope": "local"
    }


def verified_manifest_approval(evidence_ref=EVIDENCE_REF):
    return {
        "id": "restore-1", "status": "Verified", "verificationMode": "isolated-manifest",
        "measurementStatus": "not_measured", "rpoActualMinutes": None, "rtoActualMinutes": None,
        "evidenceRef": evidence_ref, "evidenceSha256": "a" * 64,
        "reportRef": "restores/restore-1/attempts/attempt-1/report.json",
        "requester": "operator-demo", "approver": "operator-approver"
    }


class S10BackupContractTests(unittest.TestCase):
    def test_write_headers_use_strong_etag_and_explicit_intent(self):
        self.assertEqual(s10_backup.write_headers("intent", 9), {
            "Idempotency-Key": "intent", "If-Match": '"9"'
        })

    def test_error_code_handles_non_json_payloads(self):
        self.assertIsNone(s10_backup.error_code(None))
        self.assertEqual(s10_backup.error_code({"error": {"code": "TENANT_REQUIRED"}}), "TENANT_REQUIRED")

    def test_single_operator_identity_fails_explicitly(self):
        with self.assertRaises(ScenarioFailure) as raised:
            s10_backup.require_independent_operator("S-10", "operator-demo", "operator-demo")
        self.assertEqual(raised.exception.step, "independent-operator")
        self.assertIn("cannot pretend to pass", str(raised.exception))

    def test_paged_items_follow_bounded_cursors_and_preserve_snapshot(self):
        client = FakeClient([
            {"items": [{"id": "one"}], "next_cursor": "next", "snapshot_at": "snapshot", "matched_total": 2, "truncated": True},
            {"items": [{"id": "two"}], "next_cursor": None, "snapshot_at": "snapshot", "matched_total": 2, "truncated": False}
        ])
        items, snapshot, total = s10_backup.paged_items(client, "S-10", "jobs", "/ops/backup-jobs", "profile")
        self.assertEqual([item["id"] for item in items], ["one", "two"])
        self.assertEqual((snapshot, total), ("snapshot", 2))

    def test_paged_items_reject_snapshot_drift(self):
        client = FakeClient([
            {"items": [], "next_cursor": "next", "snapshot_at": "first", "matched_total": 1, "truncated": True},
            {"items": [], "next_cursor": None, "snapshot_at": "second", "matched_total": 1, "truncated": False}
        ])
        with self.assertRaises(ScenarioFailure):
            s10_backup.paged_items(client, "S-10", "jobs", "/ops/backup-jobs", "profile")

    def test_profile_components_include_restore_drills_and_optional_flags(self):
        profile = {
            "postgresFull": True, "postgresPitr": True, "rustFs": True,
            "keyVault": True, "offsite": True, "restoreDrills": True
        }
        self.assertEqual(s10_backup.profile_components(profile),
            "postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills")
        self.assertEqual(s10_backup.profile_components({"restoreDrills": False}), "none")

    def scripted_run_clients(self, seeded, jobs, coverage_before, *, verified=None, coverage_after=None,
            requester_id="operator-demo", approver_id="operator-demo"):
        saved = {
            **seeded, "enabled": True, "components": "rustfs,restore_drills", "retentionDays": 35,
            "rustFs": True, "restoreDrills": True, "version": seeded["version"] + 1
        }
        restore = {"id": "restore-1", "tenantId": None, "scope": "Full"}
        expectations = [
            {},
            {"operator_id": requester_id},
            [seeded],
            {"valid": True, "issues": []},
            saved,
            jobs,
            {"items": jobs, "next_cursor": None, "snapshot_at": "snapshot", "matched_total": 1, "truncated": False},
            coverage_before,
            {"items": []},
            restore,
            {"items": [restore], "next_cursor": None, "snapshot_at": "snapshot", "matched_total": 1, "truncated": False}
        ]
        approver_expectations = [{}, {"operator_id": approver_id}]
        if verified is not None:
            expectations.append(coverage_after)
            approver_expectations.append(verified)
        requester = ScriptedClient(expectations, calls=[
            (400, {}, {"error": {"code": "TENANT_REQUIRED"}}),
            (409, {}, {"error": {"code": "SELF_APPROVAL_FORBIDDEN"}})
        ])
        approver = ScriptedClient(approver_expectations)
        return requester, approver, saved

    def test_profile_selection_prefers_explicit_default(self):
        profiles = [{"id": "z-last"}, {"id": "default"}, {"id": "a-first"}]
        self.assertEqual(s10_backup.select_backup_profile("S-10", profiles)["id"], "default")

    def test_profile_selection_accepts_sole_non_default_profile(self):
        profile = {"id": "only-profile"}
        self.assertIs(s10_backup.select_backup_profile("S-10", [profile]), profile)

    def test_profile_selection_rejects_ambiguous_profiles_without_default(self):
        with self.assertRaises(ScenarioFailure) as raised:
            s10_backup.select_backup_profile("S-10", [{"id": "one"}, {"id": "two"}])
        self.assertEqual(raised.exception.step, "load-backup-profile")
        self.assertIn("ambiguous", str(raised.exception))
        self.assertIn("id=default", str(raised.exception))

    def test_local_backup_jobs_require_one_non_null_snapshot_and_local_scope(self):
        jobs = [
            {"id": "one", "snapshotAt": SHARED_SNAPSHOT_AT, "evidenceScope": "local"},
            {"id": "two", "snapshotAt": SHARED_SNAPSHOT_AT, "evidenceScope": "local"}
        ]
        self.assertEqual(s10_backup.validate_local_backup_jobs("S-10", jobs), SHARED_SNAPSHOT_AT)
        invalid_runs = [
            [{"id": "one", "snapshotAt": None, "evidenceScope": "local"}],
            [{"id": "one", "snapshotAt": SHARED_SNAPSHOT_AT, "evidenceScope": "offsite"}],
            [
                {"id": "one", "snapshotAt": SHARED_SNAPSHOT_AT, "evidenceScope": "local"},
                {"id": "two", "snapshotAt": "2026-11-28T10:00:01Z", "evidenceScope": "local"}
            ]
        ]
        for invalid_jobs in invalid_runs:
            with self.subTest(jobs=invalid_jobs), self.assertRaises(ScenarioFailure):
                s10_backup.validate_local_backup_jobs("S-10", invalid_jobs)

    def test_coverage_before_drill_requires_measured_rpo_from_shared_snapshot(self):
        coverage = backup_coverage()
        s10_backup.require_coverage_before_drill("S-10", coverage, SHARED_SNAPSHOT_AT)
        invalid_coverage = [
            {**coverage, "rpoStatus": "unverified"},
            {**coverage, "effectiveRpoMinutes": None},
            {**coverage, "lastSuccessfulSnapshotAt": "2026-11-28T09:00:00Z"},
            {**coverage, "rtoStatus": "measured", "effectiveRtoMinutes": 5},
            {**coverage, "effectiveRtoMinutes": 5},
            {**coverage, "lastVerifiedFullRestoreAt": "2026-11-28T10:02:00Z"}
        ]
        for invalid in invalid_coverage:
            with self.subTest(coverage=invalid), self.assertRaises(ScenarioFailure):
                s10_backup.require_coverage_before_drill("S-10", invalid, SHARED_SNAPSHOT_AT)

    def test_manifest_verification_leaves_service_rto_unverified(self):
        coverage = backup_coverage()
        s10_backup.require_unverified_rto("S-10", "coverage-after-drill", coverage)
        invalid_coverage = [
            {**coverage, "rtoStatus": "measured"},
            {**coverage, "effectiveRtoMinutes": 5},
            {**coverage, "lastVerifiedFullRestoreAt": "2026-11-28T10:02:00Z"}
        ]
        for invalid in invalid_coverage:
            with self.subTest(coverage=invalid), self.assertRaises(ScenarioFailure):
                s10_backup.require_unverified_rto("S-10", "coverage-after-drill", invalid)

    def test_manifest_approval_requires_not_measured_nulls_and_persisted_evidence(self):
        verified = verified_manifest_approval()
        s10_backup.require_manifest_approval("S-10", verified, EVIDENCE_REF)
        invalid_approvals = [
            {**verified, "status": "PendingApproval"},
            {**verified, "verificationMode": "isolated-restore"},
            {**verified, "measurementStatus": "measured"},
            {**verified, "rpoActualMinutes": 5},
            {**verified, "rtoActualMinutes": 5},
            {key: value for key, value in verified.items() if key != "rpoActualMinutes"},
            {**verified, "evidenceRef": "scenario://other/evidence"},
            {**verified, "evidenceSha256": ""}
        ]
        for invalid in invalid_approvals:
            with self.subTest(approval=invalid), self.assertRaises(ScenarioFailure):
                s10_backup.require_manifest_approval("S-10", invalid, EVIDENCE_REF)

    def test_run_loads_seeded_profile_and_reaches_independent_operator_precondition(self):
        seeded = seeded_profile()
        jobs = [{
            "id": "job-1", "status": "Completed", "snapshotAt": SHARED_SNAPSHOT_AT,
            "evidenceScope": "local"
        }]
        requester, approver, _ = self.scripted_run_clients(seeded, jobs, backup_coverage())

        with patch.object(s10_backup, "ApiClient", side_effect=[requester, approver]):
            with self.assertRaises(ScenarioFailure) as raised:
                s10_backup.run()

        self.assertEqual(raised.exception.step, "independent-operator")
        load_call = next(call for call in requester.expect_calls if call[1] == "load-backup-profile")
        self.assertEqual(load_call[2:4], ("GET", "/ops/backups"))
        configure_call = next(call for call in requester.expect_calls if call[1] == "configure-backup")
        self.assertEqual(configure_call[4]["expectedVersion"], 3)
        self.assertEqual(configure_call[4]["profile"]["id"], "default")
        self.assertEqual(configure_call[4]["profile"]["components"], "rustfs,restore_drills")

    def test_run_accepts_manifest_verification_without_measured_service_rto(self):
        seeded = seeded_profile()
        jobs = [{
            "id": "job-1", "status": "Completed", "snapshotAt": SHARED_SNAPSHOT_AT,
            "evidenceScope": "local"
        }]
        coverage = backup_coverage()
        verified = verified_manifest_approval()
        requester, approver, saved = self.scripted_run_clients(
            seeded, jobs, coverage, verified=verified, coverage_after=coverage,
            approver_id="operator-approver"
        )

        with patch.object(s10_backup, "ApiClient", side_effect=[requester, approver]):
            result = s10_backup.run()

        self.assertEqual(result["profileVersion"], saved["version"])
        self.assertEqual(result["backupJobIds"], ["job-1"])
        self.assertEqual(result["restoreId"], "restore-1")
        self.assertEqual(result["approvalEvidenceRef"], EVIDENCE_REF)
        self.assertEqual(result["approvalEvidenceSha256"], "a" * 64)
        approval_call = next(call for call in approver.expect_calls if call[1] == "approve-restore")
        self.assertEqual(approval_call[3], "/ops/restores/restore-1/approve")
        self.assertEqual(approval_call[4]["verificationMode"], "isolated-manifest")
        self.assertTrue(any(call[1] == "coverage-after-drill" for call in requester.expect_calls))


if __name__ == "__main__":
    unittest.main()
