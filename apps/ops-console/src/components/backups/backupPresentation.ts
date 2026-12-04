import type { ChipTone } from '@regent/ui-shared';
import type { BackupCoverage, BackupJob, BackupProfile, RestoreJob, RestoreMeasurementStatus, RestoreScope } from '../../lib/api';
import {
  backupEvidenceScopeResource, backupSnapshotAge, backupSnapshotFreshness, coverageMetricTone, coverageStatusTone,
  effectiveRestoreMeasurementStatus, offsiteStatusResource, offsiteStatusTone, overallCoverageStatus, overallCoverageTone,
  restoreMeasurementStatusResource
} from '../../lib/overviewPresentation';

export {
  backupEvidenceScopeResource, backupSnapshotAge, backupSnapshotFreshness, coverageMetricTone, coverageStatusTone,
  effectiveRestoreMeasurementStatus, offsiteStatusResource, offsiteStatusTone, overallCoverageStatus, overallCoverageTone,
  restoreMeasurementStatusResource
};

export const BACKUP_PAGE_SIZE = 20;

export interface CompletedBackupSet {
  id: string;
  snapshotAt: string;
  jobs: BackupJob[];
}

export function enabledProfileComponents(profile: BackupProfile): string[] {
  return [
    ...(profile.postgresFull ? ['postgres'] : []),
    ...(profile.postgresPitr ? ['postgres_pitr'] : []),
    ...(profile.rustFs ? ['rustfs'] : []),
    ...(profile.keyVault ? ['keyvault'] : [])
  ];
}

export function profileComponentTokens(profile: BackupProfile): string[] {
  return [
    ...enabledProfileComponents(profile),
    ...(profile.offsite ? ['offsite'] : []),
    ...(profile.restoreDrills ? ['restore_drills'] : [])
  ];
}

export function isLocalRecoverableComponent(component: string): boolean {
  return ['postgres', 'postgres_pitr', 'rustfs', 'keyvault'].includes(component.trim().toLowerCase());
}

export function isLocalRecoverableBackupJob(job: BackupJob): boolean {
  return job.evidenceScope === 'local' && isLocalRecoverableComponent(job.component);
}

export function sharedSnapshotAt(jobs: readonly BackupJob[]): string | null {
  if (!jobs.length) return null;
  const snapshots = jobs.map(job => job.snapshotAt);
  if (snapshots.some(value => typeof value !== 'string' || !value.trim() || !Number.isFinite(Date.parse(value)))) return null;
  const snapshotAt = snapshots[0];
  return snapshotAt && new Set(snapshots).size === 1 ? snapshotAt : null;
}

export function completedBackupSets(jobs: readonly BackupJob[]): CompletedBackupSet[] {
  const groups = new Map<string, BackupJob[]>();
  for (const job of jobs) {
    if (job.status !== 'Completed' || !job.backupSetId || !isLocalRecoverableBackupJob(job)) continue;
    groups.set(job.backupSetId, [...(groups.get(job.backupSetId) ?? []), job]);
  }
  return [...groups.entries()]
    .map(([id, setJobs]) => {
      const snapshotAt = sharedSnapshotAt(setJobs);
      return snapshotAt ? { id, snapshotAt, jobs: setJobs } : null;
    })
    .filter((set): set is CompletedBackupSet => set !== null)
    .sort((left, right) => right.snapshotAt.localeCompare(left.snapshotAt));
}

export type RestoreSelectionIssue =
  | 'noProfileComponents'
  | 'missingComponents'
  | 'staleEvidence'
  | 'unsupportedEvidence'
  | 'fullScopeUnsupported'
  | 'tenantRequired'
  | 'tenantScopeUnsupported';

export interface RestoreSelectionState {
  allowed: boolean;
  issue?: RestoreSelectionIssue;
  missingComponents: string[];
}

export function restoreSelectionState(input: {
  profile: BackupProfile;
  coverage?: BackupCoverage;
  selectedSet?: CompletedBackupSet;
  scope: RestoreScope;
  tenantId?: string;
}): RestoreSelectionState {
  const requiredComponents = (input.coverage?.enabledComponents ?? enabledProfileComponents(input.profile))
    .filter(isLocalRecoverableComponent);
  const selectedComponents = new Set(input.selectedSet?.jobs.map(job => job.component) ?? []);
  const missingComponents = requiredComponents.filter(component => !selectedComponents.has(component));
  if (!input.selectedSet) return { allowed: false, missingComponents };
  const snapshotAt = sharedSnapshotAt(input.selectedSet.jobs);
  if (input.selectedSet.jobs.some(job => !isLocalRecoverableBackupJob(job))
    || !snapshotAt
    || snapshotAt !== input.selectedSet.snapshotAt) {
    return { allowed: false, issue: 'unsupportedEvidence', missingComponents };
  }
  if (input.selectedSet.jobs.some(job => job.profileVersion !== (input.profile.version ?? 1))) {
    return { allowed: false, issue: 'staleEvidence', missingComponents };
  }
  if (input.scope === 'Full') {
    if (!requiredComponents.length) return { allowed: false, issue: 'noProfileComponents', missingComponents };
    if (missingComponents.length) return { allowed: false, issue: 'missingComponents', missingComponents };
    if (input.selectedSet.jobs.some(job => job.scope !== 'Deployment' || Boolean(job.tenantId))) {
      return { allowed: false, issue: 'fullScopeUnsupported', missingComponents };
    }
    return { allowed: true, missingComponents };
  }
  if (!input.tenantId) return { allowed: false, issue: 'tenantRequired', missingComponents };
  if (input.selectedSet.jobs.some(job => job.scope !== 'Tenant' || job.tenantId !== input.tenantId)) {
    return { allowed: false, issue: 'tenantScopeUnsupported', missingComponents };
  }
  return { allowed: true, missingComponents };
}

export function jobStatusTone(status: string): ChipTone {
  if (status === 'Completed') return 'success';
  if (status === 'Blocked' || status === 'Failed') return 'error';
  return 'warning';
}

export function restoreStatusTone(status: string, measurementStatus?: RestoreMeasurementStatus | null): ChipTone {
  if (status.toLowerCase() === 'verified') return measurementStatus === 'measured' ? 'success' : 'warning';
  if (status.toLowerCase() === 'pendingapproval' || status.toLowerCase() === 'approvalattempted') return 'warning';
  return 'error';
}

export function isSelfApproval(job: RestoreJob, operatorId: string): boolean {
  return job.requester.trim().toLowerCase() === operatorId.trim().toLowerCase();
}

export function isOriginalApprover(job: RestoreJob, operatorId: string): boolean {
  const approver = job.approver?.trim();
  return Boolean(approver) && approver?.toLowerCase() === operatorId.trim().toLowerCase();
}
