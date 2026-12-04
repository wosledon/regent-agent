import { describe, expect, it } from 'vitest';
import type { AlertPage, BackupCoverage, BackupProfile } from './api';
import {
  backupCoverageTone, backupCoverageTruth, backupSnapshotAge, backupSnapshotFreshness, hasCompleteOverviewCounts, overallCoverageStatus,
  overallCoverageTone, overviewCardTone, overviewCount, overviewFreshness, overviewFreshnessWithError,
  overviewPendingApprovalsTone, overviewResponseFreshness, resolveBackupProfileSelection, summarizeOverviewAlerts,
  summarizeOverviewComponents
} from './overviewPresentation';

const now = Date.parse('2026-11-27T12:00:00Z');
const profile: BackupProfile = {
  id: 'profile-1', deploymentId: 'deployment-1', enabled: true, components: 'postgres', retentionDays: 7,
  postgresFull: true, postgresPitr: false, rustFs: false, keyVault: false, offsite: false, restoreDrills: false,
  schedule: 'daily', targetRef: '', version: 1
};
const coverage: BackupCoverage = {
  profileId: 'profile-1', enabled: true, status: 'covered', enabledComponents: ['postgres'],
  effectiveRpoMinutes: 60, effectiveRtoMinutes: 120, targetRpoMinutes: 60, targetRtoMinutes: 120,
  rpoStatus: 'measured', rtoStatus: 'measured',
  lastSuccessfulSnapshotAt: '2026-11-27T11:59:00Z', lastVerifiedFullRestoreAt: '2026-11-27T11:30:00Z',
  snapshotAt: '2026-11-27T11:59:00Z', evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null
};
const alert: AlertPage['items'][number] = {
  id: 'alert-1', tenantId: 'tenant-1', serviceName: 'api', sloName: 'availability', fingerprint: 'fp',
  level: 'L2', status: 'Firing', message: 'Latency', runbook: '', traceId: null, owner: 'SRE',
  createdAt: '2026-11-27T11:00:00Z', updatedAt: '2026-11-27T11:30:00Z', acknowledgedAt: null,
  resolvedAt: null, acknowledgedBy: null, resolution: null, resolvedBy: null, sloVersion: 1,
  recoveryObserved: false, revision: 1, history: []
};

function alertPage(overrides: Partial<AlertPage> = {}): AlertPage {
  return { items: [], next_cursor: null, snapshot_at: '2026-11-27T11:59:00Z', matched_total: 0, truncated: false, ...overrides };
}

describe('overview presentation', () => {
  it('distinguishes a valid zero from missing or invalid summaries', () => {
    expect(overviewCount(0)).toBe(0);
    expect(overviewCount(12)).toBe(12);
    for (const value of [undefined, null, -1, 1.5, NaN, Infinity, '0']) expect(overviewCount(value)).toBeNull();
  });

  it('labels missing timestamps as browser load time, never a snapshot', () => {
    expect(overviewFreshness(undefined, now, now)).toEqual({ kind: 'loaded', freshness: 'unknown', timestamp: new Date(now).toISOString() });
    expect(overviewFreshness(null, undefined, now)).toEqual({ kind: 'snapshot', freshness: 'unknown', timestamp: null });
    expect(overviewFreshness('2026-11-27T11:59:00Z', now, now).freshness).toBe('fresh');
  });

  it.each(['not-a-date', '2026-11-27T12:00:01Z', '2026-11-27T11:00:00Z'])('marks invalid, future or old timestamp %s stale', value => {
    expect(overviewFreshness(value, now, now).freshness).toBe('stale');
  });

  it('suppresses green for loading, error, stale and unknown cards', () => {
    const fresh = overviewFreshness('2026-11-27T11:59:00Z', now, now);
    expect(overviewCardTone('success', { freshness: fresh })).toBe('success');
    expect(overviewCardTone('success', { loading: true, freshness: fresh })).toBe('default');
    expect(overviewCardTone('success', { error: new Error('offline'), freshness: fresh })).toBe('default');
    expect(overviewCardTone('success', { freshness: overviewFreshness(null, undefined, now) })).toBe('default');
  });

  it('marks cached data stale on background errors and requires every summary count', () => {
    const fresh = overviewFreshness('2026-11-27T11:59:00Z', now, now);
    expect(overviewFreshnessWithError(fresh, new Error('offline'), true).freshness).toBe('stale');
    expect(overviewFreshnessWithError(fresh, new Error('offline'), false).freshness).toBe('fresh');
    expect(overviewResponseFreshness(undefined, 0, false, new Error('offline'))).toEqual({ kind: 'snapshot', freshness: 'unknown', timestamp: null });
    expect(hasCompleteOverviewCounts(0, 0, 0, 0)).toBe(true);
    expect(hasCompleteOverviewCounts(0, undefined, 0, 0)).toBe(false);
  });

  it('counts only confirmed degraded or down components as unhealthy and reports unknown separately', () => {
    expect(summarizeOverviewComponents([
      { name: 'api', status: 'Operational', latencyMs: 1, checkedAt: null, message: '' },
      { name: 'worker', status: 'Degraded', latencyMs: 1, checkedAt: null, message: '' },
      { name: 'database', status: 'Down', latencyMs: null, checkedAt: null, message: '' },
      { name: 'cache', status: 'Unknown', latencyMs: null, checkedAt: null, message: '' },
      { name: 'other', status: 'Unrecognized', latencyMs: null, checkedAt: null, message: '' }
    ])).toEqual({ unhealthy: 2, unknown: 1 });
  });

  it('uses unknown, warning and success tones only for valid missing, positive and zero pending approvals', () => {
    for (const value of [undefined, null, -1, 1.5, NaN, Infinity, '0']) expect(overviewPendingApprovalsTone(value)).toBe('default');
    expect(overviewPendingApprovalsTone(1)).toBe('warning');
    expect(overviewPendingApprovalsTone(0)).toBe('success');
  });

  it('resolves zero, one and multiple backup profiles without arbitrary selection', () => {
    expect(resolveBackupProfileSelection({ profiles: [] })).toEqual({ kind: 'not_configured' });
    expect(resolveBackupProfileSelection({ profiles: [profile], deploymentId: 'deployment-1' })).toEqual({ kind: 'selected', profile });
    expect(resolveBackupProfileSelection({ profiles: [profile, { ...profile, id: 'profile-2' }] })).toEqual({ kind: 'selection_required' });
    expect(resolveBackupProfileSelection({ profiles: undefined })).toEqual({ kind: 'selection_required' });
  });

  it('resolves an explicit valid profile id and rejects blank, unknown and oversized ids', () => {
    const secondProfile = { ...profile, id: 'profile-2' };
    expect(resolveBackupProfileSelection({ profiles: [profile, secondProfile], requestedProfileId: 'profile-2' }))
      .toEqual({ kind: 'selected', profile: secondProfile });
    for (const requestedProfileId of ['', '   ', 'missing', 'x'.repeat(201)]) {
      expect(resolveBackupProfileSelection({ profiles: [profile, secondProfile], requestedProfileId })).toEqual({ kind: 'invalid_profile_id' });
    }
  });

  it('rejects sole and explicitly requested profiles from another deployment', () => {
    expect(resolveBackupProfileSelection({ profiles: [profile], deploymentId: 'deployment-2' }))
      .toEqual({ kind: 'deployment_mismatch', profile, deploymentId: 'deployment-2' });
    expect(resolveBackupProfileSelection({ profiles: [profile], requestedProfileId: 'profile-1', deploymentId: 'deployment-2' }))
      .toEqual({ kind: 'deployment_mismatch', profile, deploymentId: 'deployment-2' });
    expect(resolveBackupProfileSelection({ profiles: [profile], deploymentId: null })).toEqual({ kind: 'selected', profile });
  });

  it('uses overall RPO and RTO coverage rather than last success presence', () => {
    expect(backupCoverageTone(coverage, { now })).toBe('success');
    expect(backupCoverageTone({ ...coverage, lastSuccessfulAt: null }, { now })).toBe('success');
    expect(backupCoverageTone({ ...coverage, rtoStatus: 'missed' }, { now })).toBe('error');
    expect(backupCoverageTone({ ...coverage, rpoStatus: 'measured', rtoStatus: 'unverified' }, { now })).toBe('warning');
  });

  it('uses one truth state to downgrade every successful coverage tone for stale snapshots and background errors', () => {
    const verifiedCoverage: BackupCoverage = {
      ...coverage, evidenceScope: 'local+offsite', offsiteStatus: 'verified', lastOffsiteVerifiedAt: '2026-11-27T11:59:00Z'
    };
    for (const truth of [
      backupCoverageTruth({ ...verifiedCoverage, snapshotAt: '2026-11-27T11:00:00Z' }, { now }),
      backupCoverageTruth(verifiedCoverage, { now, error: new Error('offline') })
    ]) {
      expect(truth).toMatchObject({
        status: 'unverified', tone: 'warning', freshness: 'stale', rpoTone: 'warning', rtoTone: 'warning',
        offsiteTone: 'warning', measurementStatus: 'measured', measurementTone: 'warning', freshnessTone: 'warning'
      });
    }
  });

  it('keeps missing and invalid snapshots non-green across all coverage tones', () => {
    for (const snapshotAt of [null, 'not-a-date', '2026-11-27T12:00:01Z']) {
      const truth = backupCoverageTruth({ ...coverage, snapshotAt }, { now });
      expect(truth.status).toBe('unverified');
      expect(truth.rpoTone).toBe('warning');
      expect(truth.rtoTone).toBe('warning');
      expect(['warning', 'neutral']).toContain(truth.offsiteTone);
      expect(truth.measurementTone).toBe('warning');
      expect(['warning', 'neutral']).toContain(truth.freshnessTone);
    }
  });

  it('gives offsite uncertainty precedence over a missed local RPO without upgrading backend status', () => {
    const missedLocal: BackupCoverage = {
      ...coverage, status: 'missed', rpoStatus: 'missed', effectiveRpoMinutes: 61, offsiteStatus: 'unverified'
    };
    expect(backupCoverageTruth(missedLocal, { now })).toMatchObject({
      status: 'unverified', tone: 'warning', rpoTone: 'error', offsiteTone: 'warning'
    });
    expect(overallCoverageStatus({ ...coverage, status: 'unverified' }, { now })).toBe('unverified');
    expect(overallCoverageStatus({ ...coverage, status: 'missed' }, { now })).toBe('missed');
  });

  it('keeps manifest-only RTO and unverified offsite evidence non-green', () => {
    expect(overallCoverageStatus({ ...coverage, status: 'unverified', rtoStatus: 'unverified', effectiveRtoMinutes: null, lastVerifiedFullRestoreAt: null }, { now })).toBe('unverified');
    expect(overallCoverageTone({ ...coverage, rtoStatus: 'unverified', effectiveRtoMinutes: null, lastVerifiedFullRestoreAt: null }, { now })).toBe('warning');
    expect(backupCoverageTone({ ...coverage, evidenceScope: 'local', offsiteStatus: 'unverified' }, { now })).toBe('warning');
    expect(backupCoverageTone({ ...coverage, evidenceScope: 'local+offsite', offsiteStatus: 'verified', lastOffsiteVerifiedAt: null }, { now })).toBe('warning');
  });

  it('uses snapshot time for age and suppresses green for missing, invalid, future, old or failed snapshots', () => {
    expect(backupSnapshotAge('2026-11-27T11:50:00Z', now)).toBe(10);
    expect(backupSnapshotFreshness('2026-11-27T11:59:00Z', now)).toBe('fresh');
    expect(backupSnapshotFreshness(null, now)).toBe('unknown');
    for (const snapshotAt of ['not-a-date', '2026-11-27T12:00:01Z', '2026-11-27T11:00:00Z']) {
      expect(backupSnapshotFreshness(snapshotAt, now)).toBe('stale');
      expect(overallCoverageTone({ ...coverage, snapshotAt }, { now })).toBe('warning');
    }
    expect(overallCoverageTone(coverage, { now, error: new Error('offline') })).toBe('warning');
  });

  it('preserves valid zero and not-configured semantics', () => {
    const zero = { ...coverage, effectiveRpoMinutes: 0, effectiveRtoMinutes: 0, targetRpoMinutes: 0, targetRtoMinutes: 0 };
    expect(overallCoverageStatus(zero, { now })).toBe('covered');
    expect(overallCoverageTone(zero, { now })).toBe('success');
    const notConfigured = { ...coverage, enabled: false, status: 'not_configured', enabledComponents: [], rpoStatus: 'not_configured', rtoStatus: 'not_configured' };
    expect(overallCoverageStatus(notConfigured, { now })).toBe('not_configured');
    expect(backupCoverageTone(notConfigured, { now })).toBe('default');
  });

  it('only treats a fully loaded alert page as globally complete', () => {
    expect(summarizeOverviewAlerts(alertPage()).complete).toBe(true);
    expect(summarizeOverviewAlerts(alertPage({ next_cursor: 'next' })).complete).toBe(false);
    expect(summarizeOverviewAlerts(alertPage({ truncated: true })).complete).toBe(false);
    expect(summarizeOverviewAlerts(alertPage({ matched_total: 1 })).complete).toBe(false);
  });

  it('keeps loaded zero distinct from global zero when the page is incomplete', () => {
    const result = summarizeOverviewAlerts(alertPage({ next_cursor: 'next', matched_total: 3 }));
    expect(result).toMatchObject({ activeCount: 0, loadedCount: 0, matchedTotal: 3, complete: false, highest: null });
  });

  it('chooses the highest loaded alert only and orders loaded rows by update time', () => {
    const result = summarizeOverviewAlerts(alertPage({
      items: [
        { ...alert, id: 'newer-low', level: 'L1', updatedAt: '2026-11-27T11:50:00Z' },
        { ...alert, id: 'older-high', level: 'L4', updatedAt: '2026-11-27T11:40:00Z' },
        { ...alert, id: 'resolved-high', level: 'L4', status: 'Resolved' }
      ], matched_total: 3
    }));
    expect(result.highest?.id).toBe('older-high');
    expect(result.activeCount).toBe(2);
  });
});
