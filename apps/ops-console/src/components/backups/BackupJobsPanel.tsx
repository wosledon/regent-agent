import type { ReactNode } from 'react';
import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DetailList, EmptyState, Stack, StatusChip, Text } from '@regent/ui-shared';
import type { BackupJobPage } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import { backupEvidenceScopeResource, jobStatusTone } from './backupPresentation';
import { CursorPagination, type CursorPaginationProps } from './CursorPagination';

interface BackupJobsPanelProps {
  jobs: UseQueryResult<BackupJobPage>;
  profileId: string;
  canRun: boolean;
  canWrite: boolean;
  isMobile: boolean;
  isRunPending: boolean;
  snapshotExpired: boolean;
  onRun: () => void;
  pagination: Omit<CursorPaginationProps, 'hasNext' | 'isFetching' | 'isMobile'>;
}

export function BackupJobsPanel({ jobs, profileId, canRun, canWrite, isMobile, isRunPending, snapshotExpired, onRun, pagination }: BackupJobsPanelProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const rows = jobs.data?.items ?? [];
  const actionStyle = isMobile ? { width: '100%', minHeight: 44 } : undefined;
  const snapshot = (value: string | null) => value && Number.isFinite(Date.parse(value)) ? format.dateTime(value) : t('common.notProvided');
  const columns = [
    { id: 'set', header: t('backupsPage.backupSet'), render: (row: typeof rows[number]) => row.backupSetId ?? t('common.notProvided') },
    { id: 'component', header: t('backupsPage.component'), render: (row: typeof rows[number]) => domainLabel(row.component) },
    { id: 'snapshot', header: t('backupsPage.snapshotAt'), render: (row: typeof rows[number]) => snapshot(row.snapshotAt) },
    { id: 'evidence', header: t('backupsPage.evidenceScope'), render: (row: typeof rows[number]) => t(backupEvidenceScopeResource(row.evidenceScope)) },
    { id: 'scope', header: t('backupsPage.scope'), render: (row: typeof rows[number]) => domainLabel(row.scope) },
    { id: 'tenant', header: t('backupsPage.tenant'), render: (row: typeof rows[number]) => row.tenantId ?? '—' },
    { id: 'status', header: t('backupsPage.status'), render: (row: typeof rows[number]) => <StatusChip label={domainLabel(row.status)} tone={jobStatusTone(row.status)} /> },
    { id: 'started', header: t('backupsPage.started'), render: (row: typeof rows[number]) => format.dateTime(row.startedAt) },
    { id: 'hash', header: t('backupsPage.hash'), render: (row: typeof rows[number]) => <Text variant="mono">{row.sha256 || '—'}</Text> },
    { id: 'error', header: t('backupsPage.error'), render: (row: typeof rows[number]) => row.error ? t('common.detailsUnavailable') : '—' }
  ];

  let content: ReactNode;
  if (jobs.isLoading) content = <LocalizedLoadingState />;
  else if (jobs.error && !jobs.data) content = <LocalizedErrorState message={localizedOpsErrorMessage(jobs.error, t)} onRetry={() => void jobs.refetch()} />;
  else if (!rows.length) content = jobs.error ? null : <EmptyState title={t('backupsPage.noJobsTitle')} description={t('backupsPage.noJobsDescription')} />;
  else if (isMobile) content = <div data-testid="backup-jobs-mobile-list">
    <Stack spacing={1.5}>
      {rows.map(job => <Card key={job.id} padding="small">
        <Stack spacing={1}>
          <Stack direction="row" spacing={1} wrap alignItems="center">
            <Text variant="bodyStrong">{domainLabel(job.component)}</Text>
            <StatusChip label={domainLabel(job.status)} tone={jobStatusTone(job.status)} />
          </Stack>
          <DetailList dense items={[
            { label: t('backupsPage.backupSet'), value: job.backupSetId ?? t('common.notProvided'), mono: true },
            { label: t('backupsPage.snapshotAt'), value: snapshot(job.snapshotAt) },
            { label: t('backupsPage.evidenceScope'), value: t(backupEvidenceScopeResource(job.evidenceScope)) },
            { label: t('backupsPage.scope'), value: domainLabel(job.scope) },
            { label: t('backupsPage.tenant'), value: job.tenantId ?? t('common.notProvided') },
            { label: t('backupsPage.started'), value: format.dateTime(job.startedAt) },
            { label: t('backupsPage.hash'), value: job.sha256 || t('common.notProvided'), mono: true },
            { label: t('backupsPage.error'), value: job.error ? t('common.detailsUnavailable') : t('common.none') }
          ]} />
        </Stack>
      </Card>)}
    </Stack>
  </div>;
  else content = <DataTable rows={rows} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" ariaLabel={t('backupsPage.jobsTitle')} loadingLabel={t('common.loadingData')} minWidth={1120} columns={columns} />;

  return <Card title={t('backupsPage.jobsTitle')} description={t('backupsPage.jobsProfileScope', { profile: profileId })}>
    <div data-testid="backup-jobs-panel">
      <Stack spacing={1.5}>
        {canWrite ? <Button onClick={onRun} disabled={!canRun || jobs.isPlaceholderData || jobs.isFetching || isRunPending} loading={isRunPending} sx={actionStyle}>{t('backupsPage.runJobs')}</Button> : null}
        {snapshotExpired ? <Text color="warning" variant="caption">{t('backupsPage.snapshotExpired')}</Text> : null}
        {jobs.isPlaceholderData ? <StatusChip label={t('backupsPage.updating')} tone="warning" /> : null}
        {jobs.error && jobs.data ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(jobs.error, t)} onRetry={() => void jobs.refetch()} /> : null}
        {content}
        {jobs.data ? <CursorPagination {...pagination} hasNext={Boolean(jobs.data.next_cursor && jobs.data.truncated)} isFetching={jobs.isFetching} isMobile={isMobile} /> : null}
      </Stack>
    </div>
  </Card>;
}
