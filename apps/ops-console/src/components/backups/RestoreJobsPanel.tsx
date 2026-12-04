import type { ReactNode } from 'react';
import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DetailList, EmptyState, Stack, StatusChip, Text } from '@regent/ui-shared';
import type { RestoreJob, RestoreJobPage } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import {
  effectiveRestoreMeasurementStatus, isOriginalApprover, isSelfApproval, restoreMeasurementStatusResource, restoreStatusTone
} from './backupPresentation';
import { CursorPagination, type CursorPaginationProps } from './CursorPagination';

interface RestoreJobsPanelProps {
  restores: UseQueryResult<RestoreJobPage>;
  profileId: string;
  operatorId: string;
  canWrite: boolean;
  isMobile: boolean;
  approvingId?: string;
  snapshotExpired: boolean;
  onApprove: (job: RestoreJob) => void;
  pagination: Omit<CursorPaginationProps, 'hasNext' | 'isFetching' | 'isMobile'>;
}

function showsApprovalAction(status: string): boolean {
  return status.toLowerCase() === 'pendingapproval' || status.toLowerCase() === 'approvalattempted';
}

export function RestoreJobsPanel({ restores, profileId, operatorId, canWrite, isMobile, approvingId, snapshotExpired, onApprove, pagination }: RestoreJobsPanelProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const rows = restores.data?.items ?? [];
  const duration = (job: RestoreJob, value: number | null | undefined) =>
    effectiveRestoreMeasurementStatus(job) === 'measured' && value != null
      ? format.duration(value, 'minute')
      : t('backupsPage.notMeasured');
  const approvalAction = (job: RestoreJob, mobile = false) => {
    const selfApproval = isSelfApproval(job, operatorId);
    const reconciliation = job.status.toLowerCase() === 'approvalattempted';
    const originalApprover = isOriginalApprover(job, operatorId);
    const wrongApprover = reconciliation && !selfApproval && !originalApprover;
    return <Stack spacing={0.5} alignItems={mobile ? 'stretch' : 'flex-end'}>
      <Button size="small" tone="secondary" disabled={selfApproval || wrongApprover || Boolean(approvingId)} loading={approvingId === job.id} onClick={() => onApprove(job)} sx={mobile ? { width: '100%', minHeight: 44 } : undefined}>{t(reconciliation ? 'backupsPage.reconcileRestore' : 'backupsPage.approveRestore')}</Button>
      {reconciliation ? <Text variant="caption" color="text.secondary">{t('backupsPage.approvalAttemptedExplanation')}</Text> : null}
      {wrongApprover ? <Text variant="caption" color="text.secondary">{t('backupsPage.approvalReconcilerRequired')}</Text> : null}
      {selfApproval ? <Text variant="caption" color="text.secondary">{t('backupsPage.selfApprovalExplanation')}</Text> : null}
    </Stack>;
  };
  const columns = [
    { id: 'status', header: t('backupsPage.status'), render: (row: RestoreJob) => <StatusChip label={domainLabel(row.status)} tone={restoreStatusTone(row.status, effectiveRestoreMeasurementStatus(row))} /> },
    { id: 'scope', header: t('backupsPage.scope'), render: (row: RestoreJob) => domainLabel(row.scope) },
    { id: 'tenant', header: t('backupsPage.tenant'), render: (row: RestoreJob) => row.tenantId ?? '—' },
    { id: 'requester', header: t('backupsPage.requester'), render: (row: RestoreJob) => row.requester },
    { id: 'approver', header: t('backupsPage.approver'), render: (row: RestoreJob) => row.approver ?? '—' },
    { id: 'version', header: t('backupsPage.profileVersion'), render: (row: RestoreJob) => row.profileVersion ?? '—' },
    { id: 'measurement', header: t('backupsPage.measurementStatus'), render: (row: RestoreJob) => t(restoreMeasurementStatusResource(effectiveRestoreMeasurementStatus(row))) },
    { id: 'rpo', header: t('backupsPage.rpo'), render: (row: RestoreJob) => duration(row, row.rpoActualMinutes) },
    { id: 'rto', header: t('backupsPage.rto'), render: (row: RestoreJob) => duration(row, row.rtoActualMinutes) },
    ...(canWrite ? [{ id: 'actions', header: t('backupsPage.actions'), align: 'right' as const, render: (row: RestoreJob) => showsApprovalAction(row.status) ? approvalAction(row) : '—' }] : [])
  ];

  let content: ReactNode;
  if (restores.isLoading) content = <LocalizedLoadingState />;
  else if (restores.error && !restores.data) content = <LocalizedErrorState message={localizedOpsErrorMessage(restores.error, t)} onRetry={() => void restores.refetch()} />;
  else if (!rows.length) content = restores.error ? null : <EmptyState title={t('backupsPage.noRestoresTitle')} description={t('backupsPage.noRestoresDescription')} />;
  else if (isMobile) content = <div data-testid="restore-jobs-mobile-list">
    <Stack spacing={1.5}>
      {rows.map(job => <Card key={job.id} padding="small">
        <Stack spacing={1}>
          <Stack direction="row" spacing={1} wrap alignItems="center">
            <Text variant="bodyStrong">{domainLabel(job.scope)}</Text>
            <StatusChip label={domainLabel(job.status)} tone={restoreStatusTone(job.status, effectiveRestoreMeasurementStatus(job))} />
          </Stack>
          <DetailList dense items={[
            { label: t('backupsPage.requester'), value: job.requester },
            { label: t('backupsPage.approver'), value: job.approver ?? t('common.notProvided') },
            { label: t('backupsPage.tenant'), value: job.tenantId ?? t('common.notProvided') },
            { label: t('backupsPage.profileVersion'), value: job.profileVersion ?? t('common.notProvided') },
            { label: t('backupsPage.measurementStatus'), value: t(restoreMeasurementStatusResource(effectiveRestoreMeasurementStatus(job))) },
            { label: t('backupsPage.rpo'), value: duration(job, job.rpoActualMinutes) },
            { label: t('backupsPage.rto'), value: duration(job, job.rtoActualMinutes) }
          ]} />
          {canWrite && showsApprovalAction(job.status) ? approvalAction(job, true) : null}
        </Stack>
      </Card>)}
    </Stack>
  </div>;
  else content = <DataTable rows={rows} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" ariaLabel={t('backupsPage.restoresTitle')} loadingLabel={t('common.loadingData')} minWidth={1280} columns={columns} />;

  return <Card title={t('backupsPage.restoresTitle')} description={t('backupsPage.jobsProfileScope', { profile: profileId })}>
    <div data-testid="restore-jobs-panel">
      <Stack spacing={1.5}>
        <Text variant="caption">{t('backupsPage.manifestVerificationExplanation')}</Text>
        {restores.isPlaceholderData ? <StatusChip label={t('backupsPage.updating')} tone="warning" /> : null}
        {snapshotExpired ? <Text color="warning" variant="caption">{t('backupsPage.snapshotExpired')}</Text> : null}
        {restores.error && restores.data ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(restores.error, t)} onRetry={() => void restores.refetch()} /> : null}
        {content}
        {restores.data ? <CursorPagination {...pagination} hasNext={Boolean(restores.data.next_cursor && restores.data.truncated)} isFetching={restores.isFetching} isMobile={isMobile} /> : null}
      </Stack>
    </div>
  </Card>;
}
