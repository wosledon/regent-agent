import { describe, expect, it } from 'vitest';
import type { BackupJob, RestoreJob } from '../../lib/api';
import { restoreApprovalEvidence } from './restoreEvidence';

const jobs: BackupJob[] = [
  { id: 'job-1', profileId: 'default', backupSetId: 'set-1', snapshotAt: '2026-11-27T10:00:00Z', evidenceScope: 'local', targetRef: '', profileVersion: 9, component: 'rustfs', scope: 'Deployment', tenantId: null, status: 'Completed', startedAt: '2026-11-27T10:00:00Z', manifestRef: 'manifest-1', sha256: 'a' },
  { id: 'job-2', profileId: 'default', backupSetId: 'set-1', snapshotAt: '2026-11-27T10:00:00Z', evidenceScope: 'local', targetRef: '', profileVersion: 9, component: 'keyvault', scope: 'Deployment', tenantId: null, status: 'Completed', startedAt: '2026-11-27T10:00:00Z', manifestRef: 'manifest-2', sha256: 'b' }
];
const restore: RestoreJob = {
  id: 'restore-1', profileId: 'default', backupIds: ['job-1', 'job-2'], profileVersion: 9,
  profileComponents: ['rustfs', 'keyvault'], backupComponents: ['rustfs', 'keyvault'], scope: 'Full', tenantId: null,
  approvalRef: 'approval-1', requester: 'operator-2', approver: null, approvedAt: null, resolution: null,
  evidenceRef: null, evidenceSha256: null, verificationMode: 'isolated-manifest', measurementStatus: 'not_measured',
  approvalAttemptId: null, approvalRequestHash: '', reportSha256: null, status: 'PendingApproval',
  requestedAt: '2026-11-27T10:01:00Z', verifiedAt: null, rpoActualMinutes: null, rtoActualMinutes: null,
  reportRef: '', error: null
};

describe('restore approval evidence', () => {
  it('uses only exact request-bound backup evidence', () => {
    expect(restoreApprovalEvidence(restore, jobs)).toEqual({
      backupSetIds: ['set-1'], missingBackupIds: [], snapshotAt: '2026-11-27T10:00:00Z', complete: true
    });
  });

  it('does not substitute backup id prefixes when an exact job is missing', () => {
    const evidence = restoreApprovalEvidence(restore, [jobs[0]]);
    expect(evidence.backupSetIds).toEqual([]);
    expect(evidence.missingBackupIds).toEqual(['job-2']);
    expect(evidence.complete).toBe(false);
  });

  it('fails closed when the request contains duplicate backup ids', () => {
    const evidence = restoreApprovalEvidence({ ...restore, backupIds: ['job-1', 'job-1', 'job-2'] }, jobs);
    expect(evidence.complete).toBe(false);
  });

  it('fails closed when a selected completed job has no manifest reference', () => {
    expect(restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], manifestRef: undefined }]).complete).toBe(false);
    expect(restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], manifestRef: '   ' }]).complete).toBe(false);
  });

  it('fails closed when a selected completed job has a blank sha256', () => {
    const evidence = restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], sha256: '   ' }]);
    expect(evidence.complete).toBe(false);
  });

  it('shows no backup set when any exact job omits its set identifier', () => {
    const evidence = restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], backupSetId: null }]);
    expect(evidence.backupSetIds).toEqual([]);
    expect(evidence.complete).toBe(false);
  });

  it('fails closed when bound profile or backup snapshots are missing', () => {
    expect(restoreApprovalEvidence({ ...restore, profileVersion: null }, jobs).complete).toBe(false);
    expect(restoreApprovalEvidence({ ...restore, profileComponents: [] }, jobs).complete).toBe(false);
    expect(restoreApprovalEvidence({ ...restore, backupComponents: [] }, jobs).complete).toBe(false);
  });

  it('fails closed when exact evidence disagrees with the request snapshot', () => {
    expect(restoreApprovalEvidence(restore, jobs.map(job => ({ ...job, profileVersion: 8 }))).complete).toBe(false);
    expect(restoreApprovalEvidence(restore, jobs.map(job => ({ ...job, scope: 'Tenant', tenantId: 'tenant-a' }))).complete).toBe(false);
    expect(restoreApprovalEvidence({ ...restore, tenantId: 'tenant-a' }, jobs).complete).toBe(false);
  });

  it('requires tenant-bound evidence for Tenant scope', () => {
    const tenantJobs = jobs.map(job => ({ ...job, scope: 'Tenant', tenantId: 'tenant-a' }));
    expect(restoreApprovalEvidence({ ...restore, scope: 'Tenant', tenantId: 'tenant-a' }, tenantJobs).complete).toBe(true);
    expect(restoreApprovalEvidence({ ...restore, scope: 'Tenant', tenantId: null }, tenantJobs).complete).toBe(false);
    expect(restoreApprovalEvidence({ ...restore, scope: 'Tenant', tenantId: 'tenant-b' }, tenantJobs).complete).toBe(false);
  });

  it('fails closed for offsite-scoped evidence', () => {
    const evidence = restoreApprovalEvidence(restore, [{ ...jobs[0], evidenceScope: 'offsite' }, jobs[1]]);
    expect(evidence.snapshotAt).toBe('2026-11-27T10:00:00Z');
    expect(evidence.complete).toBe(false);
  });

  it('fails closed when the shared recovery point is missing, invalid or inconsistent', () => {
    expect(restoreApprovalEvidence(restore, [{ ...jobs[0], snapshotAt: null }, jobs[1]]).complete).toBe(false);
    expect(restoreApprovalEvidence(restore, [{ ...jobs[0], snapshotAt: '   ' }, jobs[1]]).complete).toBe(false);
    expect(restoreApprovalEvidence(restore, [{ ...jobs[0], snapshotAt: 'not-a-timestamp' }, jobs[1]]).complete).toBe(false);
    expect(restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], snapshotAt: '2026-11-27T10:01:00Z' }]).complete).toBe(false);
    const equivalentTimestamp = restoreApprovalEvidence(restore, [jobs[0], { ...jobs[1], snapshotAt: '2026-11-27T10:00:00+00:00' }]);
    expect(equivalentTimestamp.snapshotAt).toBeNull();
    expect(equivalentTimestamp.complete).toBe(false);
  });
});
