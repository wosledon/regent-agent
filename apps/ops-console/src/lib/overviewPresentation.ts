import type { CardTone, ChipTone, Freshness } from '@regent/ui-shared';
import type { AlertPage, BackupCoverage, BackupProfile, PlatformComponentStatus, RestoreJob, RestoreMeasurementStatus } from './api';
import { statusStaleAfterMs } from './statusPresentation';

export interface OverviewFreshness {
  kind: 'snapshot' | 'loaded';
  freshness: Freshness;
  timestamp: string | null;
}

export function overviewFreshness(value: unknown, loadedAt?: number, now = Date.now()): OverviewFreshness {
  if (typeof value !== 'string' || !value.trim()) {
    return loadedAt === undefined
      ? { kind: 'snapshot', freshness: 'unknown', timestamp: null }
      : { kind: 'loaded', freshness: 'unknown', timestamp: new Date(loadedAt).toISOString() };
  }
  const timestamp = Date.parse(value);
  const valid = Number.isFinite(timestamp) && timestamp <= now && now - timestamp <= statusStaleAfterMs;
  return { kind: 'snapshot', freshness: valid ? 'fresh' : 'stale', timestamp: value };
}

export function overviewCount(value: unknown): number | null {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0 ? value : null;
}

export function overviewFreshnessWithError(
  freshness: OverviewFreshness,
  error: unknown,
  hasCachedData: boolean
): OverviewFreshness {
  return error && hasCachedData ? { ...freshness, freshness: 'stale' } : freshness;
}

export function overviewResponseFreshness(
  value: unknown,
  dataUpdatedAt: number,
  hasCachedData: boolean,
  error: unknown
): OverviewFreshness {
  return overviewFreshnessWithError(
    overviewFreshness(value, hasCachedData ? dataUpdatedAt : undefined),
    error,
    hasCachedData
  );
}

export function hasCompleteOverviewCounts(...values: unknown[]): boolean {
  return values.every(value => overviewCount(value) !== null);
}

export interface OverviewComponentHealth {
  unhealthy: number;
  unknown: number;
}

export function summarizeOverviewComponents(components: readonly PlatformComponentStatus[]): OverviewComponentHealth {
  return components.reduce<OverviewComponentHealth>((summary, component) => {
    const status = component.status.toLowerCase();
    if (status === 'degraded' || status === 'down') summary.unhealthy += 1;
    else if (status === 'unknown') summary.unknown += 1;
    return summary;
  }, { unhealthy: 0, unknown: 0 });
}

export function overviewPendingApprovalsTone(pendingCount: unknown): CardTone {
  const count = overviewCount(pendingCount);
  return count === null ? 'default' : count > 0 ? 'warning' : 'success';
}

export function overviewCardTone(
  tone: CardTone,
  state: { loading?: boolean; error?: unknown; freshness?: OverviewFreshness | null }
): CardTone {
  if (state.loading || state.error || state.freshness?.freshness !== 'fresh') return 'default';
  return tone;
}

export type BackupProfileSelection =
  | { kind: 'not_configured' }
  | { kind: 'selection_required' }
  | { kind: 'invalid_profile_id' }
  | { kind: 'selected'; profile: BackupProfile }
  | { kind: 'deployment_mismatch'; profile: BackupProfile; deploymentId: string };

export interface BackupProfileResolutionInput {
  profiles: readonly BackupProfile[] | undefined;
  requestedProfileId?: unknown;
  deploymentId?: unknown;
}

function validBackupProfileId(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0 && value.length <= 200;
}

function resolveBackupProfileDeployment(
  profile: BackupProfile,
  deploymentId: unknown
): BackupProfileSelection {
  const authenticatedDeploymentId = overviewDeploymentValue(deploymentId);
  if (authenticatedDeploymentId && overviewDeploymentValue(profile.deploymentId) !== authenticatedDeploymentId) {
    return { kind: 'deployment_mismatch', profile, deploymentId: authenticatedDeploymentId };
  }
  return { kind: 'selected', profile };
}

export function resolveBackupProfileSelection({
  profiles,
  requestedProfileId,
  deploymentId
}: BackupProfileResolutionInput): BackupProfileSelection {
  if (!profiles) return { kind: 'selection_required' };
  if (profiles.length === 0) return { kind: 'not_configured' };
  if (requestedProfileId !== undefined && requestedProfileId !== null) {
    if (!validBackupProfileId(requestedProfileId)) return { kind: 'invalid_profile_id' };
    const profile = profiles.find(item => item.id === requestedProfileId);
    return profile ? resolveBackupProfileDeployment(profile, deploymentId) : { kind: 'invalid_profile_id' };
  }
  if (profiles.length > 1) return { kind: 'selection_required' };
  return resolveBackupProfileDeployment(profiles[0], deploymentId);
}

export interface BackupCoverageTruthOptions {
  now?: number;
  error?: unknown;
}

export function backupSnapshotAge(snapshotAt: string | null | undefined, now = Date.now()): number | null {
  if (typeof snapshotAt !== 'string' || !snapshotAt.trim()) return null;
  const timestamp = Date.parse(snapshotAt);
  if (!Number.isFinite(timestamp) || timestamp > now) return null;
  return Math.max(0, Math.floor((now - timestamp) / 60_000));
}

export function backupSnapshotFreshness(snapshotAt: string | null | undefined, now = Date.now()): Freshness {
  if (typeof snapshotAt !== 'string' || !snapshotAt.trim()) return 'unknown';
  return overviewFreshness(snapshotAt, undefined, now).freshness;
}

function validCoverageMinutes(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0;
}

function validCoverageTimestamp(value: unknown, now: number): value is string {
  if (typeof value !== 'string' || !value.trim()) return false;
  const timestamp = Date.parse(value);
  return Number.isFinite(timestamp) && timestamp <= now;
}

export function coverageStatusTone(status: string): ChipTone {
  if (status === 'missed') return 'error';
  if (status === 'unverified') return 'warning';
  if (status === 'measured' || status === 'covered') return 'success';
  return 'neutral';
}

export function coverageMetricTone(
  status: string,
  effectiveMinutes: number | null | undefined,
  targetMinutes: number | null | undefined
): ChipTone {
  if (status === 'missed') return 'error';
  if (status === 'not_configured') return 'neutral';
  const validEffective = validCoverageMinutes(effectiveMinutes);
  const validTarget = validCoverageMinutes(targetMinutes);
  if (status === 'measured' && validEffective && validTarget) {
    return effectiveMinutes > targetMinutes ? 'error' : 'success';
  }
  return 'warning';
}

export interface BackupCoverageTruth {
  status: string;
  tone: CardTone;
  freshness: Freshness;
  rpoTone: ChipTone;
  rtoTone: ChipTone;
  offsiteTone: ChipTone;
  measurementStatus: RestoreMeasurementStatus;
  measurementTone: ChipTone;
  freshnessTone: ChipTone;
}

function downgradeSuccessOnUnreliableSnapshot(tone: ChipTone, reliable: boolean): ChipTone {
  return reliable || tone !== 'success' ? tone : 'warning';
}

function hasVerifiedOffsiteEvidence(coverage: BackupCoverage, now: number): boolean {
  const evidenceScope = coverage.evidenceScope?.toLowerCase();
  const offsiteStatus = coverage.offsiteStatus?.toLowerCase();
  if (offsiteStatus === 'verified') {
    return evidenceScope === 'local+offsite' && validCoverageTimestamp(coverage.lastOffsiteVerifiedAt, now);
  }
  if (offsiteStatus === 'not_configured') {
    return evidenceScope === 'local' && coverage.lastOffsiteVerifiedAt == null;
  }
  return false;
}

function resolveOverallCoverageStatus(
  coverage: BackupCoverage | undefined,
  options: BackupCoverageTruthOptions,
  freshness: Freshness
): string {
  if (!coverage) return 'unknown';
  const status = coverage.status?.toLowerCase();
  if (!coverage.enabled || !coverage.enabledComponents.length || status === 'not_configured') return 'not_configured';

  const offsiteStatus = coverage.offsiteStatus?.toLowerCase();
  if (offsiteStatus !== 'verified' && offsiteStatus !== 'not_configured') return 'unverified';
  if (!hasVerifiedOffsiteEvidence(coverage, options.now ?? Date.now())) return 'unverified';
  if (status === 'missed') return 'missed';
  if (status !== 'covered' && status !== 'measured') return 'unverified';
  if (options.error || freshness !== 'fresh') return 'unverified';

  const now = options.now ?? Date.now();
  const rpoStatus = coverage.rpoStatus?.toLowerCase();
  const rtoStatus = coverage.rtoStatus?.toLowerCase();
  if (rpoStatus === 'missed' || rtoStatus === 'missed') return 'missed';
  if (rpoStatus !== 'measured' || rtoStatus !== 'measured') return 'unverified';
  if (!validCoverageMinutes(coverage.effectiveRpoMinutes)
    || !validCoverageMinutes(coverage.effectiveRtoMinutes)
    || !validCoverageMinutes(coverage.targetRpoMinutes)
    || !validCoverageMinutes(coverage.targetRtoMinutes)) return 'unverified';
  if (coverage.effectiveRpoMinutes > coverage.targetRpoMinutes
    || coverage.effectiveRtoMinutes > coverage.targetRtoMinutes) return 'missed';
  if (!validCoverageTimestamp(coverage.lastSuccessfulSnapshotAt, now)
    || !validCoverageTimestamp(coverage.lastVerifiedFullRestoreAt, now)) return 'unverified';
  return status;
}

export function backupCoverageTruth(
  coverage: BackupCoverage | undefined,
  options: BackupCoverageTruthOptions = {}
): BackupCoverageTruth {
  const now = options.now ?? Date.now();
  const snapshotFreshness = backupSnapshotFreshness(coverage?.snapshotAt, now);
  const freshness = coverage && options.error ? 'stale' : snapshotFreshness;
  const reliable = Boolean(coverage) && !options.error && freshness === 'fresh';
  const measurementStatus: RestoreMeasurementStatus = coverage?.rtoStatus?.toLowerCase() === 'measured'
    && validCoverageMinutes(coverage.effectiveRtoMinutes)
    && validCoverageTimestamp(coverage.lastVerifiedFullRestoreAt, now)
    ? 'measured' : 'not_measured';
  const status = resolveOverallCoverageStatus(coverage, options, freshness);
  const statusTone = coverageStatusTone(status);
  const rpoTone = downgradeSuccessOnUnreliableSnapshot(
    coverageMetricTone(coverage?.rpoStatus ?? 'not_configured', coverage?.effectiveRpoMinutes, coverage?.targetRpoMinutes),
    reliable
  );
  const rtoTone = downgradeSuccessOnUnreliableSnapshot(
    coverageMetricTone(coverage?.rtoStatus ?? 'not_configured', coverage?.effectiveRtoMinutes, coverage?.targetRtoMinutes),
    reliable
  );
  const offsiteTone = downgradeSuccessOnUnreliableSnapshot(offsiteStatusTone(coverage?.offsiteStatus ?? 'not_configured'), reliable);
  const measurementTone = downgradeSuccessOnUnreliableSnapshot(measurementStatus === 'measured' ? 'success' : 'warning', reliable);
  const freshnessTone: ChipTone = freshness === 'fresh' ? 'success' : freshness === 'stale' ? 'warning' : 'neutral';

  return {
    status,
    tone: statusTone === 'neutral' ? 'default' : statusTone,
    freshness,
    rpoTone,
    rtoTone,
    offsiteTone,
    measurementStatus,
    measurementTone,
    freshnessTone
  };
}

export function overallCoverageStatus(
  coverage?: BackupCoverage,
  options: BackupCoverageTruthOptions = {}
): string {
  return backupCoverageTruth(coverage, options).status;
}

export function overallCoverageTone(
  coverage?: BackupCoverage,
  options: BackupCoverageTruthOptions = {}
): ChipTone {
  return coverageStatusTone(overallCoverageStatus(coverage, options));
}

export function backupCoverageTone(
  coverage: BackupCoverage | undefined,
  options: BackupCoverageTruthOptions = {}
): CardTone {
  return backupCoverageTruth(coverage, options).tone;
}

export function backupEvidenceScopeResource(scope: string): string {
  if (scope === 'offsite') return 'backupsPage.evidenceScopeOffsite';
  if (scope === 'local+offsite') return 'backupsPage.evidenceScopeLocalAndOffsite';
  if (scope === 'local') return 'backupsPage.evidenceScopeLocal';
  return 'common.unknown';
}

export function offsiteStatusResource(status: string): string {
  if (status === 'verified') return 'backupsPage.offsiteVerified';
  if (status === 'unverified') return 'backupsPage.offsiteUnverified';
  if (status === 'not_configured') return 'backupsPage.offsiteNotConfigured';
  return 'common.unknown';
}

export function offsiteStatusTone(status: string): ChipTone {
  if (status === 'verified') return 'success';
  if (status === 'unverified') return 'warning';
  return 'neutral';
}

export function effectiveRestoreMeasurementStatus(job: RestoreJob): RestoreMeasurementStatus {
  const rpoMeasured = typeof job.rpoActualMinutes === 'number' && Number.isFinite(job.rpoActualMinutes) && job.rpoActualMinutes >= 0;
  const rtoMeasured = typeof job.rtoActualMinutes === 'number' && Number.isFinite(job.rtoActualMinutes) && job.rtoActualMinutes >= 0;
  return job.measurementStatus === 'measured' && rpoMeasured && rtoMeasured ? 'measured' : 'not_measured';
}

export function restoreMeasurementStatusResource(status: RestoreMeasurementStatus): string {
  return status === 'measured' ? 'backupsPage.measured' : 'backupsPage.notMeasured';
}

export interface OverviewAlerts {
  activeCount: number;
  loadedCount: number;
  matchedTotal: number | null;
  complete: boolean;
  highest: AlertPage['items'][number] | null;
}

const severityRank: Record<string, number> = { L0: 0, L1: 1, L2: 2, L3: 3, L4: 4 };

export function summarizeOverviewAlerts(page: AlertPage | undefined): OverviewAlerts {
  if (!page) return { activeCount: 0, loadedCount: 0, matchedTotal: null, complete: false, highest: null };
  const active = page.items.filter(alert => alert.status !== 'Resolved')
    .sort((left, right) => right.updatedAt.localeCompare(left.updatedAt));
  const matchedTotal = overviewCount(page.matched_total);
  const complete = page.next_cursor === null && page.truncated === false
    && matchedTotal !== null && matchedTotal === page.items.length;
  const highest = [...active].sort((left, right) =>
    (severityRank[right.level] ?? -1) - (severityRank[left.level] ?? -1)
    || right.updatedAt.localeCompare(left.updatedAt))[0] ?? null;
  return { activeCount: active.length, loadedCount: page.items.length, matchedTotal, complete, highest };
}

export function overviewDeploymentValue(value: unknown): string | null {
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}
