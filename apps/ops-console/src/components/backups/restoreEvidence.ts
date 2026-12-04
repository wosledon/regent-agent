import { api, type BackupJob, type RestoreJob } from '../../lib/api';
import { sharedSnapshotAt } from './backupPresentation';

const MAX_EVIDENCE_PAGES = 20;

export interface RestoreApprovalEvidence {
  backupSetIds: string[];
  missingBackupIds: string[];
  snapshotAt: string | null;
  complete: boolean;
}

function normalizedComponents(components: readonly string[]): Set<string> {
  return new Set(components.map(component => component.trim().toLowerCase()).filter(Boolean));
}

function sameComponents(left: ReadonlySet<string>, right: ReadonlySet<string>): boolean {
  return left.size === right.size && [...left].every(component => right.has(component));
}

function hasNonBlankText(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0;
}

export function restoreApprovalEvidence(approval: RestoreJob, jobs: readonly BackupJob[]): RestoreApprovalEvidence {
  const requestedIds = [...(approval.backupIds ?? [])];
  const jobsById = new Map(jobs.map(job => [job.id, job]));
  const selectedJobs = requestedIds.map(id => jobsById.get(id)).filter((job): job is BackupJob => Boolean(job));
  const missingBackupIds = requestedIds.filter(id => !jobsById.has(id));
  const duplicateBackupIds = new Set(requestedIds).size !== requestedIds.length;
  const missingBackupSetIds = selectedJobs.some(job => !job.backupSetId);
  const missingIntegrityEvidence = selectedJobs.some(job => !hasNonBlankText(job.manifestRef) || !hasNonBlankText(job.sha256));
  const nonLocalEvidence = selectedJobs.some(job => job.evidenceScope !== 'local');
  const snapshotAt = sharedSnapshotAt(selectedJobs);
  const backupSetIds = missingBackupIds.length || missingBackupSetIds
    ? []
    : [...new Set(selectedJobs.map(job => job.backupSetId).filter((id): id is string => Boolean(id)))];
  const profileComponents = normalizedComponents(approval.profileComponents ?? []);
  const backupComponents = normalizedComponents(approval.backupComponents ?? []);
  const selectedComponents = normalizedComponents(selectedJobs.map(job => job.component));
  const missingSnapshots = approval.profileVersion == null
    || profileComponents.size === 0
    || backupComponents.size === 0
    || requestedIds.length === 0
    || duplicateBackupIds
    || missingBackupIds.length > 0
    || missingIntegrityEvidence
    || nonLocalEvidence
    || !snapshotAt
    || backupSetIds.length === 0
    || (approval.scope === 'Tenant' && !approval.tenantId);

  const evidenceMatches = selectedJobs.length === requestedIds.length
    && backupSetIds.length === 1
    && sameComponents(selectedComponents, backupComponents)
    && selectedJobs.every(job => job.profileId === approval.profileId
      && job.profileVersion === approval.profileVersion
      && job.status === 'Completed'
      && Boolean(job.backupSetId)
      && profileComponents.has(job.component.trim().toLowerCase()))
    && (approval.scope === 'Full'
      ? !approval.tenantId && sameComponents(selectedComponents, profileComponents)
        && selectedJobs.every(job => job.scope === 'Deployment' && !job.tenantId)
      : approval.scope === 'Tenant' && selectedJobs.every(job => job.scope === 'Tenant' && job.tenantId === approval.tenantId));

  return { backupSetIds, missingBackupIds, snapshotAt, complete: !missingSnapshots && evidenceMatches };
}

export async function fetchRestoreBackupEvidence(
  profileId: string,
  backupIds: readonly string[],
  context?: unknown
): Promise<BackupJob[]> {
  const wantedIds = new Set(backupIds);
  if (!wantedIds.size) return [];
  const found = new Map<string, BackupJob>();
  let cursor: string | undefined;
  let snapshotAt: string | undefined;

  for (let pageNumber = 0; pageNumber < MAX_EVIDENCE_PAGES; pageNumber += 1) {
    const page = await api.backupJobs({
      profile_id: profileId,
      limit: 100,
      ...(cursor ? { cursor } : {})
    }, context);
    if (snapshotAt && page.snapshot_at !== snapshotAt) {
      throw new Error('Backup evidence snapshot changed during pagination.');
    }
    snapshotAt = page.snapshot_at;
    for (const job of page.items) {
      if (wantedIds.has(job.id)) found.set(job.id, job);
    }
    if (found.size === wantedIds.size || !page.truncated || !page.next_cursor) break;
    cursor = page.next_cursor;
  }

  return [...found.values()];
}
