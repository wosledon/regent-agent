import { useMemo, useState } from 'react';
import { keepPreviousData, useQuery, type UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, FormField, Select, Stack, StatusChip, Text } from '@regent/ui-shared';
import { api, type BackupCoverage, type BackupJob, type BackupProfile, type RestoreScope, type TenantAccount } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { opsPollingIntervals, opsQueryKeys } from '../../lib/queryKeys';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import { completedBackupSets, restoreSelectionState } from './backupPresentation';

export interface RestoreRequestInput {
  backupIds: string[];
  scope: RestoreScope;
  tenantId?: string;
}

interface RestoreRequestCardProps {
  operatorId: string;
  profile: BackupProfile;
  coverage: UseQueryResult<BackupCoverage>;
  canWrite: boolean;
  isMobile: boolean;
  isPending: boolean;
  error: unknown;
  success: boolean;
  onRequest: (input: RestoreRequestInput) => void;
}

const BACKUP_SET_CANDIDATE_PAGE_SIZE = 100;
const MAX_BACKUP_SET_CANDIDATE_PAGES = 20;

interface BackupSetCandidateSnapshot {
  jobs: BackupJob[];
  snapshotAt: string | null;
}

async function fetchBackupSetCandidates(profileId: string, context?: unknown): Promise<BackupSetCandidateSnapshot> {
  const jobs = new Map<string, BackupJob>();
  let cursor: string | undefined;
  let snapshotAt: string | null = null;

  for (let pageNumber = 0; pageNumber < MAX_BACKUP_SET_CANDIDATE_PAGES; pageNumber += 1) {
    const page = await api.backupJobs({
      profile_id: profileId,
      limit: BACKUP_SET_CANDIDATE_PAGE_SIZE,
      ...(cursor ? { cursor } : {})
    }, context);
    const pageSnapshotAt = typeof page.snapshot_at === 'string' ? page.snapshot_at : null;
    if (!pageSnapshotAt || !Number.isFinite(Date.parse(pageSnapshotAt))
      || (snapshotAt !== null && pageSnapshotAt !== snapshotAt)) {
      return { jobs: [], snapshotAt: null };
    }
    snapshotAt = pageSnapshotAt;
    for (const job of page.items) jobs.set(job.id, job);
    if (!page.next_cursor) return { jobs: [...jobs.values()], snapshotAt };
    cursor = page.next_cursor;
  }

  return { jobs: [], snapshotAt: null };
}

export function RestoreRequestCard({ operatorId, profile, coverage, canWrite, isMobile, isPending, error, success, onRequest }: RestoreRequestCardProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const [selectedSetId, setSelectedSetId] = useState('');
  const [scope, setScope] = useState<RestoreScope>('Full');
  const [tenantSearch, setTenantSearch] = useState('');
  const [selectedTenant, setSelectedTenant] = useState<TenantAccount | null>(null);
  const tenants = useQuery({
    queryKey: [...opsQueryKeys.tenants(operatorId), 'restore-tenant-selector', tenantSearch],
    queryFn: () => api.tenants({ search: tenantSearch, limit: 20, sort: 'name', direction: 'asc' }),
    enabled: canWrite && scope === 'Tenant',
    refetchInterval: opsPollingIntervals.tenants,
    placeholderData: keepPreviousData,
    retry: false
  });
  const backupSetJobs = useQuery({
    queryKey: ['ops', operatorId, 'backup-set-candidates', profile.id],
    queryFn: context => fetchBackupSetCandidates(profile.id, context),
    enabled: canWrite,
    refetchInterval: opsPollingIntervals.backups,
    retry: false
  });
  const completedSets = useMemo(() => completedBackupSets(backupSetJobs.data?.jobs ?? []), [backupSetJobs.data?.jobs]);
  const selectedSet = completedSets.find(set => set.id === selectedSetId);
  const selection = restoreSelectionState({ profile, coverage: coverage.data, selectedSet, scope, tenantId: selectedTenant?.id });
  const tenantRows = tenants.data?.items ?? [];
  const tenantOptions = tenantRows.map(tenant => ({ value: tenant.id, label: tenant.name }));
  if (selectedTenant && !tenantRows.some(tenant => tenant.id === selectedTenant.id)) tenantOptions.unshift({ value: selectedTenant.id, label: selectedTenant.name });
  const snapshotUnavailable = backupSetJobs.isSuccess && backupSetJobs.data.snapshotAt === null;
  const canRequest = canWrite && profile.enabled && Boolean(coverage.data) && selection.allowed
    && !snapshotUnavailable && !backupSetJobs.isFetching && !backupSetJobs.error && !coverage.error && !isPending;
  const issueText = selection.issue === 'noProfileComponents' ? t('backupsPage.fullCoverageRequired')
    : selection.issue === 'missingComponents' ? t('backupsPage.fullScopeMissing', { components: format.list(selection.missingComponents.map(component => domainLabel(component))) })
      : selection.issue === 'staleEvidence' ? t('backupsPage.staleEvidence')
        : selection.issue === 'unsupportedEvidence' ? t('backupsPage.unsupportedEvidence')
          : selection.issue === 'fullScopeUnsupported' ? t('backupsPage.fullScopeUnsupported')
        : selection.issue === 'tenantRequired' ? t('backupsPage.tenantRequired')
          : selection.issue === 'tenantScopeUnsupported' ? t('backupsPage.tenantScopeUnsupported') : null;
  const selectTenant = (value: string) => {
    setSelectedTenant(current => {
      if (!value) return null;
      if (current?.id === value) return current;
      return tenantRows.find(tenant => tenant.id === value) ?? null;
    });
  };

  return <Card title={t('backupsPage.requestRestore')}>
    {!canWrite ? <Text variant="secondary">{t('backupsPage.restoreGuidance')}</Text> : <Stack spacing={2}>
      <Text variant="caption">{t('backupsPage.restoreGuidance')}</Text>
      {backupSetJobs.isLoading ? <LocalizedLoadingState inline /> : null}
      {backupSetJobs.error && backupSetJobs.data ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(backupSetJobs.error, t)} onRetry={() => void backupSetJobs.refetch()} /> : null}
      {backupSetJobs.error && !backupSetJobs.data ? <LocalizedErrorState message={localizedOpsErrorMessage(backupSetJobs.error, t)} onRetry={() => void backupSetJobs.refetch()} /> : null}
      {snapshotUnavailable ? <LocalizedErrorState message={t('backupsPage.backupSetSnapshotUnavailable')} onRetry={() => void backupSetJobs.refetch()} /> : null}
      {backupSetJobs.isSuccess && !snapshotUnavailable && !completedSets.length ? <EmptyState title={t('backupsPage.noCompletedSetsTitle')} description={t('backupsPage.noCompletedSetsDescription')} compact /> : null}
      {completedSets.length ? <Stack spacing={2}>
        <FormField label={t('backupsPage.completedSetLabel')}>
          <Select label={t('backupsPage.completedSetLabel')} value={selectedSet?.id ?? ''} onChange={setSelectedSetId} disabled={isPending} options={[
            { value: '', label: t('backupsPage.selectCompletedSet') },
            ...completedSets.map(set => ({ value: set.id, label: t('backupsPage.backupSetOption', {
              id: set.id, components: format.list(set.jobs.map(job => domainLabel(job.component))), snapshot: format.dateTime(set.snapshotAt)
            }) }))
          ]} />
        </FormField>
        <FormField label={t('backupsPage.restoreScopeLabel')}>
          <Select label={t('backupsPage.restoreScopeLabel')} value={scope} onChange={setScope} disabled={isPending} options={[
            { value: 'Full', label: domainLabel('Full') }, { value: 'Tenant', label: domainLabel('Tenant') }
          ]} />
        </FormField>
        {scope === 'Tenant' ? <FormField label={t('backupsPage.tenantLabel')} hint={t('backupsPage.tenantHint')} required>
          <Select label={t('backupsPage.tenantLabel')} value={selectedTenant?.id ?? ''} options={tenantOptions} onChange={selectTenant}
            onClear={() => setSelectedTenant(null)} onSearchChange={setTenantSearch} searchable loading={tenants.isFetching}
            noOptionsText={t('backupsPage.noTenantOptions')} disabled={isPending} />
        </FormField> : null}
        {scope === 'Tenant' && tenants.error ? <LocalizedErrorState inline stale={Boolean(tenants.data)} message={localizedOpsErrorMessage(tenants.error, t)} onRetry={() => void tenants.refetch()} /> : null}
        {issueText ? <Text color="error" variant="caption">{issueText}</Text> : null}
        <Button onClick={() => selectedSet && onRequest({ backupIds: selectedSet.jobs.map(job => job.id), scope, tenantId: scope === 'Tenant' ? selectedTenant?.id : undefined })}
          disabled={!canRequest} loading={isPending} sx={isMobile ? { width: '100%', minHeight: 44 } : undefined}>{t('backupsPage.requestRestore')}</Button>
      </Stack> : null}
      {success ? <StatusChip label={t('backupsPage.requestSuccess')} tone="success" /> : null}
      {error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
    </Stack>}
  </Card>;
}
