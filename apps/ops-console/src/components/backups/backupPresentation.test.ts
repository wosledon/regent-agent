import { describe, expect, it } from 'vitest';
import type { BackupJob, BackupProfile, RestoreJob } from '../../lib/api';
import {
  completedBackupSets, coverageMetricTone, enabledProfileComponents, isOriginalApprover, profileComponentTokens,
  restoreSelectionState, restoreStatusTone, sharedSnapshotAt
} from './backupPresentation';

const profile: BackupProfile = {
  id: 'profile-1', deploymentId: 'deployment-1', enabled: true,
  components: 'postgres,rustfs,offsite,restore_drills', retentionDays: 7,
  postgresFull: true, postgresPitr: false, rustFs: true, keyVault: false,
  offsite: true, restoreDrills: true, schedule: 'daily', targetRef: 'offsite://target', version: 3
};

function job(overrides: Partial<BackupJob> = {}): BackupJob {
  return {
    id: 'job-1', profileId: 'profile-1', backupSetId: 'set-1', snapshotAt: '2026-11-27T10:00:00Z',
    evidenceScope: 'local', targetRef: '', profileVersion: 3, component: 'postgres', scope: 'Deployment',
    tenantId: null, status: 'Completed', startedAt: '2026-11-27T10:00:00Z', manifestRef: 'manifest-1', sha256: 'a',
    ...overrides
  };
}

describe('backup presentation', () => {
  it('serializes every profile token while keeping run components local and recoverable', () => {
    expect(profileComponentTokens(profile)).toEqual(['postgres', 'rustfs', 'offsite', 'restore_drills']);
    expect(enabledProfileComponents(profile)).toEqual(['postgres', 'rustfs']);
  });

  it('excludes offsite jobs from restore backup sets and orders by shared snapshot time', () => {
    const older = job({ id: 'older', backupSetId: 'older-set', snapshotAt: '2026-11-27T09:00:00Z' });
    const newer = job({ id: 'newer', backupSetId: 'newer-set', snapshotAt: '2026-11-27T10:00:00Z' });
    const offsite = job({ id: 'offsite', backupSetId: 'newer-set', component: 'offsite', evidenceScope: 'offsite', targetRef: 'offsite://target' });
    expect(completedBackupSets([older, offsite, newer]).map(set => set.id)).toEqual(['newer-set', 'older-set']);
    expect(completedBackupSets([older, offsite, newer])[0].jobs.map(item => item.id)).toEqual(['newer']);
  });

  it('uses SnapshotAt rather than StartedAt and excludes legacy or inconsistent sets', () => {
    const newerSnapshot = job({
      id: 'newer-snapshot', backupSetId: 'newer-set', snapshotAt: '2026-11-27T10:00:00Z', startedAt: '2025-01-01T00:00:00Z'
    });
    const olderSnapshot = job({
      id: 'older-snapshot', backupSetId: 'older-set', snapshotAt: '2026-11-27T09:00:00Z', startedAt: '2026-11-28T00:00:00Z'
    });
    const legacy = job({ id: 'legacy', backupSetId: 'legacy-set', snapshotAt: null, startedAt: '2099-01-01T00:00:00Z' });
    const inconsistent = [
      job({ id: 'inconsistent-a', backupSetId: 'inconsistent-set', snapshotAt: '2026-11-27T11:00:00Z' }),
      job({ id: 'inconsistent-b', backupSetId: 'inconsistent-set', snapshotAt: '2026-11-27T11:01:00Z' })
    ];
    const sets = completedBackupSets([olderSnapshot, legacy, newerSnapshot, ...inconsistent]);
    expect(sets.map(set => set.id)).toEqual(['newer-set', 'older-set']);
    expect(sets[0].snapshotAt).toBe('2026-11-27T10:00:00Z');
  });

  it('rejects blank, invalid and non-identical shared snapshot timestamps', () => {
    expect(sharedSnapshotAt([job({ snapshotAt: '   ' })])).toBeNull();
    expect(sharedSnapshotAt([job({ snapshotAt: 'not-a-timestamp' })])).toBeNull();
    expect(sharedSnapshotAt([job(), job({ id: 'job-2', component: 'rustfs', snapshotAt: '2026-11-27T10:00:01Z' })])).toBeNull();
    expect(sharedSnapshotAt([job(), job({ id: 'job-2', component: 'rustfs', snapshotAt: '2026-11-27T10:00:00+00:00' })])).toBeNull();
    expect(completedBackupSets([job({ backupSetId: 'invalid-set', snapshotAt: 'not-a-timestamp' })])).toEqual([]);
  });

  it('fails closed unless selected restore evidence is local and shares one recovery point', () => {
    const selectedSet = { id: 'set-1', snapshotAt: '2026-11-27T10:00:00Z', jobs: [job(), job({ id: 'job-2', component: 'rustfs' })] };
    expect(restoreSelectionState({ profile, selectedSet, scope: 'Full' })).toMatchObject({ allowed: true });
    expect(restoreSelectionState({ profile, selectedSet: { ...selectedSet, jobs: [job({ evidenceScope: 'offsite' })] }, scope: 'Full' }))
      .toMatchObject({ allowed: false, issue: 'unsupportedEvidence' });
    expect(restoreSelectionState({ profile, selectedSet: { ...selectedSet, snapshotAt: '', jobs: [job({ snapshotAt: null })] }, scope: 'Full' }))
      .toMatchObject({ allowed: false, issue: 'unsupportedEvidence' });
    expect(restoreSelectionState({ profile, selectedSet: { ...selectedSet, jobs: [job(), job({ id: 'job-2', component: 'rustfs', snapshotAt: '2026-11-27T10:01:00Z' })] }, scope: 'Full' }))
      .toMatchObject({ allowed: false, issue: 'unsupportedEvidence' });
  });

  it('keeps zero measured values valid and missing values unverified', () => {
    expect(coverageMetricTone('measured', 0, 0)).toBe('success');
    expect(coverageMetricTone('measured', null, 0)).toBe('warning');
    expect(coverageMetricTone('not_configured', null, null)).toBe('neutral');
  });

  it('does not treat manifest-only verification as measured service recovery', () => {
    expect(restoreStatusTone('Verified', 'not_measured')).toBe('warning');
    expect(restoreStatusTone('Verified', 'measured')).toBe('success');
  });

  it('marks approval attempts for reconciliation and identifies only the original approver', () => {
    const attempt: RestoreJob = {
      id: 'restore-1', profileId: 'profile-1', backupIds: ['job-1'], profileVersion: 3,
      profileComponents: ['postgres'], backupComponents: ['postgres'], scope: 'Full', tenantId: null,
      approvalRef: 'approval-1', requester: 'operator-2', approver: 'operator-1', approvedAt: '2026-11-27T10:00:00Z',
      resolution: 'Verified', evidenceRef: 'evidence://restore-1', evidenceSha256: 'a', verificationMode: 'isolated-manifest',
      measurementStatus: 'not_measured', approvalAttemptId: 'attempt-1', approvalRequestHash: 'b', reportSha256: 'c',
      status: 'ApprovalAttempted', requestedAt: '2026-11-27T10:00:00Z', verifiedAt: null,
      rpoActualMinutes: null, rtoActualMinutes: null, reportRef: '', error: null
    };
    expect(restoreStatusTone(attempt.status, 'not_measured')).toBe('warning');
    expect(isOriginalApprover(attempt, 'OPERATOR-1')).toBe(true);
    expect(isOriginalApprover(attempt, 'operator-3')).toBe(false);
  });
});
