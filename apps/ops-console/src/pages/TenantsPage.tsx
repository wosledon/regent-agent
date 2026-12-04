import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import {
  Button, Card, ConfirmDialog, DataTable, EmptyState, FilterBar, FormField, Grid, Icon, MetricCard,
  PageHeader, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { OperationsLink } from '../components/OperationsLink';
import { api, createWriteIntent, type TenantAccount, type WriteIntent } from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';
import { clearCursorPage, useUrlCursorPage } from '../lib/useUrlCursorPage';
import { resolveTenantListReturnPath, tenantDetailPath } from '../lib/tenantNavigation';

type TenantStatusFilter = '' | 'Active' | 'Suspended';
type TenantStatus = 'Active' | 'Suspended';
type TenantSort = 'name' | 'status' | 'updatedAt' | 'employees' | 'runnerCount';
type StatusChange = { tenant: TenantAccount; status: TenantStatus; reason: string; intent: WriteIntent };

const tenantSorts: readonly TenantSort[] = ['name', 'status', 'updatedAt', 'employees', 'runnerCount'];

function tenantSort(value: string | null): TenantSort {
  return tenantSorts.find(sort => sort === value) ?? 'name';
}

function tenantStatus(value: string | null): TenantStatusFilter {
  return value === 'Active' || value === 'Suspended' ? value : '';
}

export function TenantsPage({ operatorId, canWrite = false }: { operatorId: string; canWrite?: boolean }) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const location = useLocation();
  const [params, setParams] = useSearchParams();
  const pagination = useUrlCursorPage();
  const tenantsKey = opsQueryKeys.tenants(operatorId);
  const search = params.get('search') ?? '';
  const statusFilter = tenantStatus(params.get('status'));
  const sort = tenantSort(params.get('sort'));
  const direction = params.get('direction') === 'desc' ? 'desc' : 'asc';
  const tenants = useQuery({
    queryKey: [...tenantsKey, { search, status: statusFilter, sort, direction, cursor: pagination.cursor }],
    queryFn: () => api.tenants({ search, status: statusFilter, sort, direction, limit: 10, cursor: pagination.cursor }),
    refetchInterval: opsPollingIntervals.tenants,
    placeholderData: keepPreviousData
  });
  const [statusChange, setStatusChange] = useState<StatusChange | null>(null);
  const [reasonError, setReasonError] = useState(false);
  const update = useMutation({
    mutationFn: (change: StatusChange) => api.setTenantStatus(change.tenant.id, change.status, change.reason.trim(),
      change.tenant.version, { idempotencyKey: change.intent.idempotencyKey, ifMatch: `"${change.tenant.version}"` }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: tenantsKey });
      setStatusChange(null);
      setReasonError(false);
    }
  });

  const rows = tenants.data?.items ?? [];
  const matchedTotal = tenants.data?.matched_total ?? 0;
  const summary = tenants.data?.summary;
  const activeTenants = summary?.active ?? 0;
  const suspendedTenants = summary?.suspended ?? 0;
  const totalRunners = summary?.totalRunners ?? 0;
  const totalEmployees = summary?.totalEmployees ?? 0;
  const tenantsUpdating = tenants.isPlaceholderData || tenants.isFetching;
  const listReturnPath = resolveTenantListReturnPath(`${location.pathname}${location.search}${location.hash}`);
  const statusOptions = [
    { value: '', label: t('tenantsPage.status') },
    { value: 'Active', label: domainLabel('Active') },
    { value: 'Suspended', label: domainLabel('Suspended') }
  ] as const;
  const sortOptions = [
    { value: 'name', label: t('tenantsPage.sortName') },
    { value: 'status', label: t('tenantsPage.sortStatus') },
    { value: 'updatedAt', label: t('tenantsPage.sortUpdated') },
    { value: 'employees', label: t('tenantsPage.sortEmployees') },
    { value: 'runnerCount', label: t('tenantsPage.sortRunners') }
  ] as const;
  const directionOptions = [
    { value: 'asc', label: t('tenantsPage.ascending') },
    { value: 'desc', label: t('tenantsPage.descending') }
  ] as const;

  const updateParams = (changes: Record<string, string | null>, resetPage = true) => {
    const next = new URLSearchParams(params);
    for (const [key, value] of Object.entries(changes)) {
      if (value) next.set(key, value);
      else next.delete(key);
    }
    if (resetPage) clearCursorPage(next);
    setParams(next, { replace: true });
  };

  const openTenantDetail = (tenantId: string) => {
    navigate(tenantDetailPath(tenantId, listReturnPath), { state: { returnTo: listReturnPath } });
  };

  const openStatusChange = (tenant: TenantAccount, status: TenantStatus) => {
    if (tenantsUpdating) return;
    update.reset();
    setReasonError(false);
    setStatusChange({ tenant, status, reason: '', intent: createWriteIntent() });
  };

  const refreshForRetry = async () => {
    if (!statusChange) return;
    const detail = await api.tenantDetail(statusChange.tenant.id);
    update.reset();
    setReasonError(false);
    setStatusChange({ ...statusChange, tenant: detail.account, intent: createWriteIntent() });
  };

  const confirmTitle = statusChange?.status === 'Suspended' ? t('tenantsPage.suspend') : t('tenantsPage.activate');
  const confirmDescription = statusChange?.status === 'Suspended'
    ? t('tenantsPage.confirmSuspend', { name: statusChange.tenant.name })
    : statusChange ? t('tenantsPage.confirmActivate', { name: statusChange.tenant.name }) : undefined;
  const canConfirm = Boolean(statusChange?.reason.trim());

  if (tenants.isLoading) return <LocalizedLoadingState />;
  if (tenants.error && !tenants.data) {
    return <LocalizedErrorState message={localizedOpsErrorMessage(tenants.error, t)} onRetry={() => void tenants.refetch()} />;
  }

  return (
    <Stack spacing={2.5}>
      <PageHeader title={t('tenantsPage.title')} description={t('tenantsPage.description')} />
      {!canWrite ? <Text variant="caption">{t('tenantsPage.readOnly')}</Text> : null}
      {tenantsUpdating ? <StatusChip label={t('tenantsPage.updating')} tone="warning" /> : null}
      {tenants.error ? (
        <LocalizedErrorState inline stale message={localizedOpsErrorMessage(tenants.error, t)} onRetry={() => void tenants.refetch()} />
      ) : null}
      {update.isSuccess ? <StatusChip label={t('tenantsPage.updated')} tone="success" /> : null}
      {update.error && !statusChange ? <LocalizedErrorState inline message={localizedOpsErrorMessage(update.error, t)} /> : null}

      <Grid columns={4} spacing={1.5}>
        <MetricCard label={domainLabel('Active')} value={format.number(activeTenants)} icon="success" tone="success" />
        <MetricCard label={domainLabel('Suspended')} value={format.number(suspendedTenants)} icon="warning" tone="warning" />
        <MetricCard label={t('tenantsPage.employees')} value={format.number(totalEmployees)} icon="tenants" />
        <MetricCard label={t('tenantsPage.runners')} value={format.number(totalRunners)} icon="agent" />
      </Grid>

      <FilterBar action={<Text variant="caption">{t('tenantsPage.resultSummary', { matched: format.number(matchedTotal), shown: format.number(rows.length) })}</Text>}>
        <TextInput
          value={search}
          onChange={value => updateParams({ search: value || null })}
          placeholder={t('tenantsPage.search')}
          startAdornment={<Icon name="search" />}
          inputProps={{ 'aria-label': t('tenantsPage.search') }}
          sx={{ width: { xs: '100%', sm: 280 } }}
        />
        <Select label={t('tenantsPage.status')} value={statusFilter} options={statusOptions} onChange={value => updateParams({ status: value || null })} />
        <Select label={t('tenantsPage.sort')} value={sort} options={sortOptions} onChange={value => updateParams({ sort: value })} />
        <Select label={t('tenantsPage.direction')} value={direction} options={directionOptions} onChange={value => updateParams({ direction: value })} />
      </FilterBar>

      {!rows.length ? (
        <Card padding="small">
          <EmptyState
            title={matchedTotal ? t('tenantsPage.noMatchesTitle') : t('tenantsPage.noTenantsTitle')}
            description={matchedTotal ? t('tenantsPage.noMatchesDescription') : t('tenantsPage.noTenantsDescription')}
            compact
          />
        </Card>
      ) : isMobile ? (
        <Stack spacing={1.5} data-testid="tenants-mobile-list">
          {rows.map(tenant => {
            const suspending = tenant.status === 'Active';
            return (
              <Card key={tenant.id} padding="small">
                <Stack spacing={1.25}>
                  <Stack spacing={0.25}>
                    <OperationsLink to={tenantDetailPath(tenant.id, listReturnPath)}>{tenant.name}</OperationsLink>
                    <Text variant="caption" color="text.secondary">{tenant.id}</Text>
                  </Stack>
                  <Stack direction="row" spacing={1} wrap alignItems="center">
                    <StatusChip label={domainLabel(tenant.status)} tone={tenant.status === 'Active' ? 'success' : 'warning'} />
                    <Text variant="caption">{t('tenantsPage.version')} · {format.number(tenant.version)}</Text>
                  </Stack>
                  <Text variant="caption">{t('tenantsPage.employees')} · {format.number(tenant.employees)} · {t('tenantsPage.runners')} · {format.number(tenant.runnerCount)}</Text>
                  <Stack spacing={1}>
                    <Button tone="neutral" onClick={() => openTenantDetail(tenant.id)} sx={{ width: '100%', minHeight: 44 }}>
                      {t('tenantsPage.details')}
                    </Button>
                    {canWrite ? (
                      <Button
                        tone={suspending ? 'danger' : 'secondary'}
                        disabled={tenantsUpdating || update.isPending}
                        loading={update.isPending && update.variables?.tenant.id === tenant.id}
                        onClick={() => openStatusChange(tenant, suspending ? 'Suspended' : 'Active')}
                        sx={{ width: '100%', minHeight: 44 }}
                      >
                        {suspending ? t('tenantsPage.suspend') : t('tenantsPage.activate')}
                      </Button>
                    ) : null}
                  </Stack>
                </Stack>
              </Card>
            );
          })}
        </Stack>
      ) : (
        <Card title={t('tenantsPage.cardTitle')} padding="small">
          <DataTable
            rows={rows}
            getRowId={row => row.id}
            density="compact"
            ariaLabel={t('tenantsPage.cardTitle')}
            loadingLabel={t('common.loadingData')}
            emptyTitle={t('common.noRecords')}
            columns={[
              {
                id: 'name',
                header: t('tenantsPage.tenant'),
                render: row => <Stack spacing={0.25}><OperationsLink to={tenantDetailPath(row.id, listReturnPath)}>{row.name}</OperationsLink><Text variant="caption" color="text.secondary">{row.id}</Text></Stack>
              },
              {
                id: 'status',
                header: t('tenantsPage.status'),
                render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Active' ? 'success' : 'warning'} />
              },
              { id: 'employees', header: t('tenantsPage.employees'), numeric: true, render: row => format.number(row.employees) },
              { id: 'runners', header: t('tenantsPage.runners'), numeric: true, render: row => format.number(row.runnerCount) },
              {
                id: 'version',
                header: t('tenantsPage.version'),
                numeric: true,
                render: row => <Text variant="mono">{format.number(row.version)}</Text>
              },
              ...(canWrite ? [{
                id: 'actions',
                header: t('tenantsPage.actions'),
                align: 'right' as const,
                render: (row: TenantAccount) => {
                  const suspending = row.status === 'Active';
                  return (
                    <Button
                      tone={suspending ? 'danger' : 'secondary'}
                      size="small"
                      disabled={tenantsUpdating || update.isPending}
                      loading={update.isPending && update.variables?.tenant.id === row.id}
                      onClick={() => openStatusChange(row, suspending ? 'Suspended' : 'Active')}
                    >
                      {suspending ? t('tenantsPage.suspend') : t('tenantsPage.activate')}
                    </Button>
                  );
                }
              }] : [])
            ]}
          />
        </Card>
      )}

      <Stack direction="row" spacing={1} alignItems="center" sx={{ justifyContent: 'space-between' }}>
        <Button tone="neutral" disabled={!pagination.hasPrevious || tenants.isFetching} onClick={pagination.previousPage}>{t('tenantsPage.previous')}</Button>
        <Text variant="caption">{t('tenantsPage.page', { page: pagination.page })}</Text>
        <Button tone="neutral" disabled={!tenants.data?.next_cursor || tenants.isFetching} onClick={() => pagination.nextPage(tenants.data?.next_cursor ?? null)}>{t('tenantsPage.next')}</Button>
      </Stack>

      <ConfirmDialog
        open={Boolean(statusChange)}
        title={confirmTitle}
        description={confirmDescription}
        confirmLabel={confirmTitle}
        cancelLabel={t('common.cancel')}
        tone={statusChange?.status === 'Suspended' ? 'danger' : 'primary'}
        loading={update.isPending || tenantsUpdating}
        onClose={() => { update.reset(); setStatusChange(null); setReasonError(false); }}
        onConfirm={() => {
          if (tenantsUpdating) return;
          if (!statusChange || !canConfirm) { setReasonError(true); return; }
          update.mutate(statusChange);
        }}
      >
        <FormField label={t('tenantsPage.reasonLabel')} hint={t('tenantsPage.reasonHint')} error={reasonError && !canConfirm ? t('tenantsPage.reasonRequired') : undefined} required>
          <TextInput
            value={statusChange?.reason ?? ''}
            onChange={value => { setReasonError(false); setStatusChange(current => current ? { ...current, reason: value } : current); }}
            disabled={update.isPending}
            required
            multiline
            minRows={3}
            inputProps={{ maxLength: 500, 'aria-label': t('tenantsPage.reasonLabel') }}
          />
        </FormField>
        {update.error ? (
          <LocalizedErrorState inline message={localizedOpsErrorMessage(update.error, t)} onRetry={() => { void refreshForRetry().catch(() => undefined); }} />
        ) : null}
      </ConfirmDialog>
    </Stack>
  );
}
