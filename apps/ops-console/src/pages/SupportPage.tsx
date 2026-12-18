import { useMemo, useRef, useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';
import {
  Button, Card, ConfirmDialog, DataTable, DetailList, EmptyState, FormField, Grid, Icon,
  MetricCard, PageHeader, ScrollRegion, SegmentedControl, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { api, createWriteIntent, type SupportGrant, type TenantAccount, type WriteIntent } from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { effectiveGrantStatus, isMissingLifecycleTimestamp } from '../lib/grantLifecycle';
import { localizedCount } from '../lib/localizedCount';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';
import { useUrlCursorPage } from '../lib/useUrlCursorPage';

type SupportConfirmation = { type: 'approve' | 'revoke'; grant: SupportGrant; intent: WriteIntent } | null;
type CreateGrantInput = { tenantId: string; approvalRef: string; intent: WriteIntent };

function tenantName(grant: SupportGrant, tenants: readonly TenantAccount[]) {
  return tenants.find(tenant => tenant.id === grant.tenantId)?.name ?? grant.tenantId;
}

export function SupportPage({ operatorId, canWrite = false, canReadTenants = false }: { operatorId: string; canWrite?: boolean; canReadTenants?: boolean }) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const [workspaceParams, setWorkspaceParams] = useSearchParams();
  const requestedWorkspace = workspaceParams.get('workspace');
  const workspace = requestedWorkspace === 'history' || requestedWorkspace === 'approvals' || requestedWorkspace === 'all' ? requestedWorkspace : 'requests';
  const showAll = workspace === 'all';
  const showRequest = showAll || workspace === 'requests';
  const showHistory = showAll || workspace === 'history' || (workspace === 'requests' && !isMobile);
  const showPending = showAll || workspace === 'approvals';
  const queryClient = useQueryClient();
  const pagination = useUrlCursorPage();
  const grantsKey = opsQueryKeys.grants(operatorId);
  const grants = useQuery({
    queryKey: [...grantsKey, pagination.cursor],
    queryFn: () => api.grants({ limit: 20, cursor: pagination.cursor }),
    refetchInterval: opsPollingIntervals.grants,
    placeholderData: keepPreviousData
  });
  const [tenantSearch, setTenantSearch] = useState('');
  const [selectedTenant, setSelectedTenant] = useState<TenantAccount | null>(null);
  const tenants = useQuery({
    queryKey: [...opsQueryKeys.tenants(operatorId), { search: tenantSearch }],
    queryFn: () => api.tenants({ search: tenantSearch, limit: 20, sort: 'name', direction: 'asc' }),
    enabled: canReadTenants,
    refetchInterval: canReadTenants ? opsPollingIntervals.tenants : false,
    placeholderData: keepPreviousData
  });
  const [tenantId, setTenantId] = useState('');
  const [approvalRef, setApprovalRef] = useState('');
  const [confirmation, setConfirmation] = useState<SupportConfirmation>(null);
  const createIntent = useRef<{ key: string; intent: WriteIntent } | null>(null);
  const invalidate = () => queryClient.invalidateQueries({ queryKey: grantsKey });
  const create = useMutation({
    mutationFn: ({ tenantId: selectedTenant, approvalRef: reference, intent }: CreateGrantInput) =>
      api.createGrant(selectedTenant, reference, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      createIntent.current = null;
      setTenantId('');
      setSelectedTenant(null);
      setTenantSearch('');
      setApprovalRef('');
      await invalidate();
    }
  });
  const approve = useMutation({
    mutationFn: ({ grant, intent }: { grant: SupportGrant; intent: WriteIntent }) =>
      api.approveGrant(grant.id, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => { await invalidate(); setConfirmation(null); }
  });
  const revoke = useMutation({
    mutationFn: ({ grant, intent }: { grant: SupportGrant; intent: WriteIntent }) =>
      api.revokeGrant(grant.id, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => { await invalidate(); setConfirmation(null); }
  });

  const grantRows = useMemo(() => grants.data?.items ?? [], [grants.data?.items]);
  const tenantRows = useMemo(() => canReadTenants ? tenants.data?.items ?? [] : [], [canReadTenants, tenants.data?.items]);
  const tenantOptions = useMemo(() => {
    const options = tenantRows.map(tenant => ({ value: tenant.id, label: tenant.name }));
    if (selectedTenant && !tenantRows.some(tenant => tenant.id === selectedTenant.id)) {
      options.unshift({ value: selectedTenant.id, label: selectedTenant.name });
    }
    return options;
  }, [tenantRows, selectedTenant]);
  const tenantLookupRows = selectedTenant && !tenantRows.some(tenant => tenant.id === selectedTenant.id)
    ? [selectedTenant, ...tenantRows]
    : tenantRows;
  const summary = grants.data?.summary;
  const pendingCount = summary?.pending ?? 0;
  const activeCount = summary?.active ?? 0;
  const expiredCount = summary?.expired ?? 0;
  const revokedCount = summary?.revoked ?? 0;
  const totalCount = summary?.total ?? 0;
  const grantsUpdating = grants.isPlaceholderData || grants.isFetching;
  const pendingGrants = useMemo(
    () => grantRows.filter(grant => effectiveGrantStatus(grant) === 'Pending').sort((left, right) => left.expiresAt.localeCompare(right.expiresAt)),
    [grantRows]
  );
  const otherGrants = useMemo(
    () => grantRows.filter(grant => effectiveGrantStatus(grant) !== 'Pending').sort((left, right) => {
      const statusOrder = Number(effectiveGrantStatus(right) === 'Active') - Number(effectiveGrantStatus(left) === 'Active');
      return statusOrder || left.expiresAt.localeCompare(right.expiresAt);
    }),
    [grantRows]
  );
  const lifecycle = (value: string | null | undefined) => isMissingLifecycleTimestamp(value) ? t('common.never') : format.dateTime(value);
  const isSelfApproval = (grant: SupportGrant) => grant.operatorId.toLowerCase() === operatorId.toLowerCase();
  const canApprove = (grant: SupportGrant) => effectiveGrantStatus(grant) === 'Pending' && !isSelfApproval(grant) && Boolean(grant.approvalRef);
  const approvalExplanation = (grant: SupportGrant) => isSelfApproval(grant)
    ? t('supportPage.selfApprovalExplanation')
    : effectiveGrantStatus(grant) === 'Expired' ? t('supportPage.expiredApprovalExplanation') : null;

  if (grants.isLoading) return <LocalizedLoadingState />;
  if (grants.error && !grants.data) {
    return <LocalizedErrorState message={localizedOpsErrorMessage(grants.error, t)} onRetry={() => void grants.refetch()} />;
  }

  const mutationError = approve.error ?? revoke.error;
  const successMessage = revoke.isSuccess ? t('supportPage.revoked')
    : approve.isSuccess ? t('supportPage.approved')
      : create.isSuccess ? t('supportPage.requested') : null;
  const confirmationGrant = confirmation?.grant;
  const confirmationTenant = confirmationGrant ? tenantName(confirmationGrant, tenantLookupRows) : '';
  const confirmTitle = confirmation?.type === 'revoke' ? t('supportPage.revoke') : t('supportPage.approve');
  const confirmDescription = confirmation?.type === 'approve' && confirmationGrant
    ? `${t('supportPage.confirmApprove', {
      scope: domainLabel(confirmationGrant.scope),
      tenant: confirmationTenant,
      expires: format.dateTime(confirmationGrant.expiresAt)
    })}\n${t('supportPage.approvalRefLabel')}: ${confirmationGrant.approvalRef ?? t('common.notProvided')}`
    : confirmation?.type === 'revoke'
      ? t('supportPage.confirmRevoke', { tenant: confirmationTenant })
      : undefined;
  const confirmationError = confirmation?.type === 'revoke' ? revoke.error : approve.error;
  const selectTenant = (value: string) => {
    setTenantId(value);
    setSelectedTenant(current => {
      if (!value) return null;
      if (current?.id === value) return current;
      return tenantRows.find(tenant => tenant.id === value) ?? null;
    });
  };
  const clearTenant = () => {
    setTenantId('');
    setSelectedTenant(null);
  };
  const requestGrant = () => {
    const reference = approvalRef.trim();
    const key = `${tenantId}\n${reference}`;
    if (!createIntent.current || createIntent.current.key !== key) createIntent.current = { key, intent: createWriteIntent() };
    create.mutate({ tenantId, approvalRef: reference, intent: createIntent.current.intent });
  };

  const approveAction = (grant: SupportGrant, mobile = false) => {
    const explanation = approvalExplanation(grant);
    return (
      <Stack spacing={0.5} alignItems={mobile ? 'stretch' : 'flex-end'}>
        <Button
          size="small"
          disabled={grantsUpdating || approve.isPending || revoke.isPending || !canApprove(grant)}
          loading={approve.isPending && approve.variables?.grant.id === grant.id}
          onClick={() => {
            if (grantsUpdating) return;
            approve.reset();
            setConfirmation({ type: 'approve', grant, intent: createWriteIntent() });
          }}
          fullWidth={mobile}
        >
          {t('supportPage.approve')}
        </Button>
        {explanation ? <Text variant="caption" color="text.secondary">{explanation}</Text> : null}
      </Stack>
    );
  };
  const revokeAction = (grant: SupportGrant, mobile = false) => (
    <Button
      tone="danger"
      size="small"
      disabled={grantsUpdating || approve.isPending || revoke.isPending}
      loading={revoke.isPending && revoke.variables?.grant.id === grant.id}
      onClick={() => {
        if (grantsUpdating) return;
        revoke.reset();
        setConfirmation({ type: 'revoke', grant, intent: createWriteIntent() });
      }}
      fullWidth={mobile}
    >
      {t('supportPage.revoke')}
    </Button>
  );

  return (
    <Stack spacing={2.5}>
      <PageHeader title={t('supportPage.title')} description={t('supportPage.description')} />
      {!canWrite ? <Text variant="caption">{t('supportPage.readOnly')}</Text> : null}
      {grantsUpdating ? <StatusChip label={t('supportPage.updating')} tone="warning" /> : null}
      {successMessage ? <StatusChip label={successMessage} tone="success" /> : null}
      {mutationError && !confirmation ? <LocalizedErrorState inline message={localizedOpsErrorMessage(mutationError, t)} /> : null}
      {grants.error ? (
        <LocalizedErrorState inline stale message={localizedOpsErrorMessage(grants.error, t)} onRetry={() => void grants.refetch()} />
      ) : null}

      <Grid columns={5} spacing={1.5}>
        <MetricCard
          label={t('overviewPage.pendingApprovalsTitle')}
          value={localizedCount(t, format, 'overviewPage.pendingApprovals', pendingCount)}
          icon="approvals"
          tone={pendingCount ? 'warning' : 'success'}
          hint={t('supportPage.auditHint')}
        />
        <MetricCard
          label={t('overviewPage.activeGrantsTitle')}
          value={localizedCount(t, format, 'overviewPage.activeGrants', activeCount)}
          icon="support"
          tone="success"
          hint={t('supportPage.auditHint')}
        />
        <MetricCard label={domainLabel('Expired')} value={format.number(expiredCount)} icon="journal" tone="warning" />
        <MetricCard label={domainLabel('Revoked')} value={format.number(revokedCount)} icon="journal" />
        <MetricCard
          label={t('supportPage.accessRequests')}
          value={localizedCount(t, format, 'supportPage.grantCount', totalCount)}
          icon="journal"
          hint={t('supportPage.description')}
        />
      </Grid>
      <SegmentedControl value={workspace} ariaLabel={t('supportPage.title')} onChange={value => {
        const next = new URLSearchParams(workspaceParams);
        next.set('workspace', value);
        setWorkspaceParams(next);
      }} options={[
        { value: 'requests', label: t('supportPage.requestTitle') },
        { value: 'history', label: t('supportPage.accessRequests') },
        { value: 'approvals', label: t('overviewPage.pendingApprovalsTitle') },
        { value: 'all', label: t('common.all') }
      ]} />

      {showPending && pendingGrants.length ? (
        <Card title={t('overviewPage.pendingApprovalsTitle')} description={t('supportPage.description')} padding="small">
          {isMobile ? (
            <Stack spacing={1.5} data-testid="support-mobile-pending">
              {pendingGrants.map(grant => (
                <Card key={grant.id} padding="small">
                  <Stack spacing={1.25}>
                    <Stack spacing={0.25}><Text variant="bodyStrong">{tenantName(grant, tenantLookupRows)}</Text><Text variant="caption" color="text.secondary">{grant.operatorId}</Text></Stack>
                    <Stack direction="row" spacing={1} wrap alignItems="center"><StatusChip label={domainLabel(effectiveGrantStatus(grant))} tone="warning" /><Text variant="caption">{domainLabel(grant.scope)}</Text></Stack>
                    <DetailList dense items={[
                      { label: t('supportPage.expires'), value: format.dateTime(grant.expiresAt) },
                      { label: t('supportPage.created'), value: lifecycle(grant.createdAt) },
                      { label: t('supportPage.approvalRefLabel'), value: grant.approvalRef || t('common.notProvided'), mono: true }
                    ]} />
                    {canWrite ? approveAction(grant, true) : null}
                  </Stack>
                </Card>
              ))}
            </Stack>
          ) : (
            <DataTable
              rows={pendingGrants}
              getRowId={row => row.id}
              density="compact"
              ariaLabel={t('overviewPage.pendingApprovalsTitle')}
              loadingLabel={t('common.loadingData')}
              emptyTitle={t('common.noRecords')}
              columns={[
                { id: 'tenant', header: t('supportPage.tenant'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{tenantName(row, tenantLookupRows)}</Text><Text variant="caption" color="text.secondary">{row.operatorId}</Text></Stack> },
                { id: 'scope', header: t('supportPage.scope'), render: row => domainLabel(row.scope) },
                { id: 'status', header: t('supportPage.status'), render: row => <StatusChip label={domainLabel(effectiveGrantStatus(row))} tone="warning" /> },
                { id: 'expires', header: t('supportPage.expires'), render: row => format.dateTime(row.expiresAt) },
                { id: 'created', header: t('supportPage.created'), render: row => lifecycle(row.createdAt) },
                { id: 'evidence', header: t('supportPage.approvalRefLabel'), render: row => <Text variant="mono" color={row.approvalRef ? 'text.secondary' : 'error'}>{row.approvalRef || t('common.notProvided')}</Text> },
                ...(canWrite ? [{ id: 'actions', header: t('supportPage.actions'), align: 'right' as const, render: (row: SupportGrant) => approveAction(row) }] : [])
              ]}
            />
          )}
        </Card>
      ) : null}

      {showHistory && !grantRows.length ? (
        <Card padding="small"><EmptyState title={t('supportPage.noGrantsTitle')} description={t('supportPage.noGrantsDescription')} compact /></Card>
      ) : null}

      {(showRequest && canWrite) || (showHistory && otherGrants.length) ? (
        <Grid columns={showRequest && canWrite && showHistory && otherGrants.length ? 2 : 1} spacing={1.5} alignItems="start">
          {showRequest && canWrite ? (
            <Card title={t('supportPage.requestTitle')} padding="small">
              {tenants.error ? <LocalizedErrorState inline stale={Boolean(tenants.data)} message={localizedOpsErrorMessage(tenants.error, t)} onRetry={() => void tenants.refetch()} /> : null}
              {tenants.isLoading ? <LocalizedLoadingState inline /> : null}
              {!tenants.isLoading && !tenants.error && !tenantRows.length && !tenantSearch && !selectedTenant ? (
                <EmptyState title={t('supportPage.noTenantsTitle')} description={t('supportPage.noTenantsDescription')} compact />
              ) : null}
              <Stack spacing={2}>
                <FormField label={t('supportPage.tenantLabel')} hint={t('supportPage.tenantHint')}>
                  <Select
                    label={t('supportPage.tenantLabel')}
                    value={tenantId}
                    onChange={selectTenant}
                    onClear={clearTenant}
                    onSearchChange={setTenantSearch}
                    loading={tenants.isFetching}
                    noOptionsText={t('supportPage.noTenantOptions')}
                    disabled={create.isPending}
                    options={tenantOptions}
                    searchable
                  />
                </FormField>
                <FormField label={t('supportPage.approvalRefLabel')} hint={t('supportPage.approvalRefHint')}>
                  <TextInput value={approvalRef} onChange={setApprovalRef} disabled={create.isPending} inputProps={{ 'aria-label': t('supportPage.approvalRefAria') }} />
                </FormField>
                {import.meta.env.DEV ? <Text variant="caption" color="text.secondary">{t('supportPage.demoApprovalHint')}</Text> : null}
                <DetailList dense columns={2} items={[
                  { label: t('supportPage.scope'), value: domainLabel('ReadOnly') },
                  { label: t('supportPage.expires'), value: format.duration(30, 'minute') }
                ]} />
                <Button startIcon={<Icon name="plus" />} onClick={requestGrant} disabled={!tenantId || !approvalRef.trim() || create.isPending} loading={create.isPending} fullWidthOnMobile>
                  {t('supportPage.requestButton')}
                </Button>
                {create.error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(create.error, t)} /> : null}
              </Stack>
            </Card>
          ) : null}

          {showHistory && otherGrants.length ? (
            <Card title={t('supportPage.accessRequests')} padding="small">
              <ScrollRegion maxHeight={isMobile ? 360 : 400} label={t('supportPage.accessRequests')}>
              {isMobile ? (
                <Stack spacing={1.5} data-testid="support-mobile-other">
                  {otherGrants.map(grant => (
                    <Card key={grant.id} padding="small">
                      <Stack spacing={1.25}>
                        <Stack spacing={0.25}><Text variant="bodyStrong">{tenantName(grant, tenantLookupRows)}</Text><Text variant="caption" color="text.secondary">{grant.operatorId}</Text></Stack>
                        <Stack direction="row" spacing={1} wrap alignItems="center"><StatusChip label={domainLabel(effectiveGrantStatus(grant))} tone={effectiveGrantStatus(grant) === 'Active' ? 'success' : 'warning'} /><Text variant="caption">{domainLabel(grant.scope)}</Text></Stack>
                        <DetailList dense items={[
                          { label: t('supportPage.expires'), value: format.dateTime(grant.expiresAt) },
                          { label: t('supportPage.created'), value: lifecycle(grant.createdAt) },
                          { label: t('supportPage.approvedAt'), value: lifecycle(grant.approvedAt) },
                          { label: t('supportPage.revokedAt'), value: lifecycle(grant.revokedAt) },
                          { label: t('supportPage.approvalRefLabel'), value: grant.approvalRef || t('common.notProvided'), mono: true }
                        ]} />
                        {canWrite && effectiveGrantStatus(grant) !== 'Revoked' ? revokeAction(grant, true) : null}
                      </Stack>
                    </Card>
                  ))}
                </Stack>
              ) : (
                <DataTable
                  rows={otherGrants}
                  getRowId={row => row.id}
                  density="compact"
                  ariaLabel={t('supportPage.accessRequests')}
                  loadingLabel={t('common.loadingData')}
                  emptyTitle={t('common.noRecords')}
                  minWidth={1080}
                  columns={[
                    { id: 'tenant', header: t('supportPage.tenant'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{tenantName(row, tenantLookupRows)}</Text><Text variant="caption" color="text.secondary">{row.operatorId}</Text></Stack> },
                    { id: 'scope', header: t('supportPage.scope'), render: row => domainLabel(row.scope) },
                    { id: 'status', header: t('supportPage.status'), render: row => <StatusChip label={domainLabel(effectiveGrantStatus(row))} tone={effectiveGrantStatus(row) === 'Active' ? 'success' : 'warning'} /> },
                    { id: 'expires', header: t('supportPage.expires'), render: row => format.dateTime(row.expiresAt) },
                    {
                      id: 'lifecycle',
                      header: t('supportPage.lifecycle'),
                      render: row => <Stack spacing={0.25}>
                        <Text variant="caption">{t('supportPage.created')} · {lifecycle(row.createdAt)}</Text>
                        <Text variant="caption">{t('supportPage.approvedAt')} · {lifecycle(row.approvedAt)}</Text>
                        <Text variant="caption">{t('supportPage.revokedAt')} · {lifecycle(row.revokedAt)}</Text>
                      </Stack>
                    },
                    { id: 'evidence', header: t('supportPage.approvalRefLabel'), render: row => <Text variant="mono" color={row.approvalRef ? 'text.secondary' : 'error'}>{row.approvalRef || t('common.notProvided')}</Text> },
                    ...(canWrite ? [{
                      id: 'actions', header: t('supportPage.actions'), align: 'right' as const,
                      render: (row: SupportGrant) => effectiveGrantStatus(row) === 'Revoked' ? '—' : revokeAction(row)
                    }] : [])
                  ]}
                />
              )}
              </ScrollRegion>
              <Text variant="caption">{t('supportPage.auditHint')}</Text>
            </Card>
          ) : null}
        </Grid>
      ) : null}

      {showHistory ? <Stack direction="row" spacing={1} alignItems="center" justifyContent="space-between">
        <Button tone="neutral" disabled={!pagination.hasPrevious || grants.isFetching} onClick={pagination.previousPage}>{t('supportPage.previous')}</Button>
        <Text variant="caption">{t('supportPage.page', { page: pagination.page })}</Text>
        <Button tone="neutral" disabled={!grants.data?.next_cursor || grants.isFetching} onClick={() => pagination.nextPage(grants.data?.next_cursor ?? null)}>{t('supportPage.next')}</Button>
      </Stack> : null}

      <ConfirmDialog
        open={Boolean(confirmation)}
        title={confirmTitle}
        description={<Text component="span" preserveLines>{confirmDescription}</Text>}
        confirmLabel={confirmTitle}
        cancelLabel={t('common.cancel')}
        tone={confirmation?.type === 'revoke' ? 'danger' : 'primary'}
        loading={grantsUpdating || (confirmation?.type === 'revoke' ? revoke.isPending : approve.isPending)}
        onClose={() => { approve.reset(); revoke.reset(); setConfirmation(null); }}
        onConfirm={() => {
          if (grantsUpdating || !confirmationGrant || !confirmation) return;
          if (confirmation.type === 'approve') approve.mutate({ grant: confirmationGrant, intent: confirmation.intent });
          else revoke.mutate({ grant: confirmationGrant, intent: confirmation.intent });
        }}
      >
        {confirmationError ? <LocalizedErrorState inline message={localizedOpsErrorMessage(confirmationError, t)} /> : null}
      </ConfirmDialog>
    </Stack>
  );
}
