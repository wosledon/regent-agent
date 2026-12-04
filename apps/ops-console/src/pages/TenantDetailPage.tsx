import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { Button, Card, DataTable, DetailList, EmptyState, PageHeader, Stack, StatusChip, Text } from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { api, type SupportGrant } from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { effectiveGrantStatus, isMissingLifecycleTimestamp } from '../lib/grantLifecycle';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { resolveTenantListReturnPath } from '../lib/tenantNavigation';

interface TenantDetailPageProps {
  operatorId: string;
  canReadAudit?: boolean;
  canReadSupport: boolean;
}

export function TenantDetailPage({ operatorId, canReadAudit = false, canReadSupport }: TenantDetailPageProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const navigate = useNavigate();
  const location = useLocation();
  const { tenantId = '' } = useParams();
  const queryReturnTo = new URLSearchParams(location.search).get('returnTo');
  const stateReturnTo = typeof location.state === 'object' && location.state !== null && 'returnTo' in location.state
    ? location.state.returnTo
    : null;
  const returnTo = resolveTenantListReturnPath(queryReturnTo, stateReturnTo);
  const detail = useQuery({
    queryKey: opsQueryKeys.tenantDetail(operatorId, tenantId),
    queryFn: () => api.tenantDetail(tenantId),
    refetchInterval: opsPollingIntervals.tenants
  });
  const lifecycle = (value: string | null | undefined) => isMissingLifecycleTimestamp(value) ? t('common.never') : format.dateTime(value);

  if (detail.isLoading) return <LocalizedLoadingState />;
  if (detail.error && !detail.data) {
    return <LocalizedErrorState message={localizedOpsErrorMessage(detail.error, t)} onRetry={() => void detail.refetch()} />;
  }
  if (!detail.data) return <LocalizedErrorState message={t('common.errors.notFound')} />;

  const { account, supportGrants, recentAuditEvents } = detail.data;
  const grantColumns = [
    { id: 'scope', header: t('tenantDetailPage.scope'), render: (grant: SupportGrant) => domainLabel(grant.scope) },
    {
      id: 'status',
      header: t('tenantDetailPage.status'),
      render: (grant: SupportGrant) => <StatusChip label={domainLabel(effectiveGrantStatus(grant))} tone={effectiveGrantStatus(grant) === 'Active' ? 'success' : 'warning'} />
    },
    { id: 'expires', header: t('tenantDetailPage.expires'), render: (grant: SupportGrant) => format.dateTime(grant.expiresAt) },
    { id: 'created', header: t('tenantDetailPage.created'), render: (grant: SupportGrant) => lifecycle(grant.createdAt) },
    { id: 'approved', header: t('tenantDetailPage.approved'), render: (grant: SupportGrant) => lifecycle(grant.approvedAt) },
    { id: 'revoked', header: t('tenantDetailPage.revoked'), render: (grant: SupportGrant) => lifecycle(grant.revokedAt) }
  ];

  return (
    <Stack spacing={2.5}>
      <PageHeader
        title={account.name}
        description={t('tenantDetailPage.description')}
        actions={<Button tone="neutral" onClick={() => navigate(returnTo)}>{t('tenantDetailPage.back')}</Button>}
      />
      {detail.error ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(detail.error, t)} onRetry={() => void detail.refetch()} /> : null}
      <Card title={t('tenantDetailPage.accountTitle')} padding="small">
        <DetailList
          dense
          columns={2}
          items={[
            { label: t('tenantDetailPage.accountId'), value: account.id, mono: true },
            { label: t('tenantDetailPage.name'), value: account.name },
            { label: t('tenantDetailPage.status'), value: <StatusChip label={domainLabel(account.status)} tone={account.status === 'Active' ? 'success' : 'warning'} /> },
            { label: t('tenantDetailPage.version'), value: format.number(account.version) },
            { label: t('tenantDetailPage.statusReason'), value: account.statusReason || t('common.notProvided') },
            { label: t('tenantDetailPage.updatedAt'), value: isMissingLifecycleTimestamp(account.updatedAt) ? t('common.never') : format.dateTime(account.updatedAt) },
            { label: t('tenantDetailPage.employees'), value: format.number(account.employees) },
            { label: t('tenantDetailPage.runners'), value: format.number(account.runnerCount) }
          ]}
        />
      </Card>

      <Card title={t('tenantDetailPage.grantsTitle')} padding="small">
        {!canReadSupport ? (
          <LocalizedErrorState inline permissionDenied message={t('common.errors.permissionDenied')} />
        ) : supportGrants.length ? (
          <DataTable rows={supportGrants} getRowId={grant => grant.id} density="compact" ariaLabel={t('tenantDetailPage.grantsTitle')} loadingLabel={t('common.loadingData')} columns={grantColumns} minWidth={960} />
        ) : (
          <EmptyState title={t('tenantDetailPage.noGrantsTitle')} description={t('tenantDetailPage.noGrantsDescription')} compact />
        )}
      </Card>

      {canReadAudit ? <Card title={t('tenantDetailPage.operationsTitle')} padding="small">
        {recentAuditEvents.length ? (
          <DataTable
            rows={recentAuditEvents}
            getRowId={audit => audit.id}
            density="compact"
            ariaLabel={t('tenantDetailPage.operationsTitle')}
            loadingLabel={t('common.loadingData')}
            minWidth={840}
            columns={[
              { id: 'action', header: t('tenantDetailPage.action'), render: audit => <Text variant="mono">{audit.action ?? t('common.notProvided')}</Text> },
              { id: 'operator', header: t('tenantDetailPage.operator'), render: audit => audit.operator_id ?? t('common.notProvided') },
              { id: 'target', header: t('tenantDetailPage.target'), render: audit => <Text variant="mono">{audit.target ?? t('common.notProvided')}</Text> },
              { id: 'request', header: t('tenantDetailPage.requestId'), render: audit => <Text variant="mono">{audit.request_id ?? t('common.notProvided')}</Text> },
              {
                id: 'transition',
                header: t('tenantDetailPage.transition'),
                render: audit => audit.before_status || audit.after_status
                  ? `${domainLabel(audit.before_status)} → ${domainLabel(audit.after_status)}`
                  : t('common.none')
              },
              { id: 'reason', header: t('tenantDetailPage.reasonRecorded'), render: audit => audit.reason_recorded ? t('common.yes') : t('common.no') },
              { id: 'time', header: t('tenantDetailPage.time'), render: audit => format.dateTime(audit.created_at) }
            ]}
          />
        ) : (
          <EmptyState title={t('tenantDetailPage.noOperationsTitle')} description={t('tenantDetailPage.noOperationsDescription')} compact />
        )}
      </Card> : <LocalizedErrorState inline permissionDenied message={t('common.errors.permissionDenied')} />}
    </Stack>
  );
}
