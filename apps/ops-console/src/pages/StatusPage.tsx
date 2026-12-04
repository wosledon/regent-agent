import { useRef, useState, type ReactNode } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import {
  Button, Card, DataTable, DetailList, EmptyState, FormField, Grid, MetricCard,
  PageHeader, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { OperationsDialog } from '../components/OperationsDialog';
import {
  IncidentDetailDialog, IncidentPublishPreview, IncidentResolutionDialog
} from '../components/incidents/IncidentDialogs';
import { PublicStatusLayout } from '../app/PublicStatusLayout';
import {
  api, createWriteIntent, type CreatePlatformIncidentRequest, type IncidentResolutionRequest,
  type PlatformIncident, type WriteIntent
} from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { localizedCount } from '../lib/localizedCount';
import { platformStatusTone, statusFreshness } from '../lib/statusPresentation';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';
import { useUrlCursorPage } from '../lib/useUrlCursorPage';
import { useHashSectionScroll } from '../lib/useHashSectionScroll';

interface KeyedIntent {
  key: string;
  intent: WriteIntent;
}

function intentFor(current: KeyedIntent | null, key: string): KeyedIntent {
  return current?.key === key ? current : { key, intent: createWriteIntent() };
}

const emptyIncidentDraft: CreatePlatformIncidentRequest = {
  title: '', message: '', public_impact: '', severity: 'SEV3', commander: '', owner: ''
};

export function StatusPage({ operational = false, canWrite = false, operatorId = '' }: {
  operational?: boolean;
  canWrite?: boolean;
  operatorId?: string;
}) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const queryClient = useQueryClient();
  const pagination = useUrlCursorPage();
  const statusKey = operational ? opsQueryKeys.operationalStatus(operatorId) : opsQueryKeys.publicStatus();
  const incidentsKey = opsQueryKeys.incidents(operatorId);
  const status = useQuery({
    queryKey: statusKey,
    queryFn: operational ? api.operationalStatus : api.status,
    refetchInterval: opsPollingIntervals.status
  });
  const incidents = useQuery({
    queryKey: [...incidentsKey, pagination.cursor ?? null],
    queryFn: () => api.incidents({ limit: 20, cursor: pagination.cursor, sort: 'startedAt', direction: 'desc' }),
    enabled: operational,
    refetchInterval: opsPollingIntervals.incidents,
    placeholderData: keepPreviousData
  });
  useHashSectionScroll(`${status.dataUpdatedAt}:${incidents.dataUpdatedAt}`);
  const [draft, setDraft] = useState<CreatePlatformIncidentRequest>(emptyIncidentDraft);
  const [publishOpen, setPublishOpen] = useState(false);
  const [resolutionTarget, setResolutionTarget] = useState<PlatformIncident | null>(null);
  const [detailId, setDetailId] = useState<string | null>(null);
  const publishIntent = useRef<KeyedIntent | null>(null);
  const resolveIntent = useRef<KeyedIntent | null>(null);
  const acknowledgeIntent = useRef<KeyedIntent | null>(null);
  const refreshIntent = useRef<KeyedIntent | null>(null);
  const incidentDetail = useQuery({
    queryKey: opsQueryKeys.incidentDetail(operatorId, detailId ?? ''),
    queryFn: () => api.incident(detailId ?? ''),
    enabled: operational && Boolean(detailId),
    refetchInterval: opsPollingIntervals.incidents
  });
  const invalidateIncidents = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: statusKey }),
    queryClient.invalidateQueries({ queryKey: incidentsKey }),
    ...(detailId ? [queryClient.invalidateQueries({ queryKey: opsQueryKeys.incidentDetail(operatorId, detailId) })] : [])
  ]);
  const refreshStatus = useMutation({
    mutationFn: () => api.refreshStatus({ idempotencyKey: (refreshIntent.current ??= intentFor(null, 'refresh')).intent.idempotencyKey }),
    onSuccess: data => {
      refreshIntent.current = null;
      queryClient.setQueryData(statusKey, data);
    }
  });
  const createIncident = useMutation({
    mutationFn: ({ value, intent }: { value: CreatePlatformIncidentRequest; intent: WriteIntent }) =>
      api.createIncident(value, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      publishIntent.current = null;
      setDraft(emptyIncidentDraft);
      setPublishOpen(false);
      await invalidateIncidents();
    }
  });
  const acknowledge = useMutation({
    mutationFn: ({ id, intent }: { id: string; intent: WriteIntent }) =>
      api.acknowledgeIncident(id, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      acknowledgeIntent.current = null;
      await invalidateIncidents();
    }
  });
  const resolve = useMutation({
    mutationFn: ({ incident, request, intent }: { incident: PlatformIncident; request: IncidentResolutionRequest; intent: WriteIntent }) =>
      api.resolveIncident(incident.id, request, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      resolveIntent.current = null;
      setResolutionTarget(null);
      await invalidateIncidents();
    }
  });

  const wrap = (content: ReactNode) => operational ? content : <PublicStatusLayout>{content}</PublicStatusLayout>;
  const data = status.data;
  const freshness = data ? statusFreshness(data) : null;
  const stale = Boolean(status.error && data) || Boolean(freshness?.stale);
  const overallTone = data ? platformStatusTone(data.overall_status, { stale, snapshotAt: freshness?.snapshotAt }) : 'neutral';
  const operationalRows = incidents.data?.items ?? [];
  const publicRows = !operational && data ? data.incidents : [];
  const incidentTone = (operational ? data?.incidents ?? [] : publicRows).some(incident => incident.status !== 'Resolved') ? 'warning' : 'default';
  const detail = incidentDetail.data;
  const mutationError = refreshStatus.error ?? createIncident.error ?? acknowledge.error ?? resolve.error;
  const successMessage = resolve.isSuccess ? t('statusPage.incidentResolved')
    : acknowledge.isSuccess ? t('statusPage.incidentAcknowledged')
      : createIncident.isSuccess ? t('statusPage.incidentPublished')
        : refreshStatus.isSuccess ? t('statusPage.healthRefreshed') : null;
  const openPublishPreview = () => {
    const value = {
      title: draft.title.trim(), message: draft.message.trim(), public_impact: draft.public_impact.trim(),
      severity: draft.severity, commander: draft.commander.trim(), owner: draft.owner.trim()
    };
    if (!value.title || !value.message || !value.public_impact || !value.commander || !value.owner) return;
    setDraft(value);
    createIncident.reset();
    setPublishOpen(true);
  };
  const confirmPublish = () => {
    const key = JSON.stringify(draft);
    publishIntent.current = intentFor(publishIntent.current, key);
    createIncident.mutate({ value: draft, intent: publishIntent.current.intent });
  };
  const openResolution = (incident: PlatformIncident) => {
    resolve.reset();
    setResolutionTarget(incident);
  };
  const confirmResolution = (request: IncidentResolutionRequest) => {
    if (!resolutionTarget) return;
    const key = `${resolutionTarget.id}:${JSON.stringify(request)}`;
    resolveIntent.current = intentFor(resolveIntent.current, key);
    resolve.mutate({ incident: resolutionTarget, request, intent: resolveIntent.current.intent });
  };
  const acknowledgeIncident = (incident: PlatformIncident) => {
    const key = `acknowledge:${incident.id}`;
    acknowledgeIntent.current = intentFor(acknowledgeIntent.current, key);
    acknowledge.mutate({ id: incident.id, intent: acknowledgeIntent.current.intent });
  };
  const updateDraft = <K extends keyof CreatePlatformIncidentRequest>(key: K, value: CreatePlatformIncidentRequest[K]) =>
    setDraft(current => ({ ...current, [key]: value }));
  const operationalActions = (incident: PlatformIncident, mobile = false) => {
    if (!canWrite || incident.status === 'Resolved') return null;
    const actionStyle = mobile ? { width: '100%', minHeight: 44 } : undefined;
    return <Stack direction={mobile ? 'column' : 'row'} spacing={0.75} wrap alignItems={mobile ? 'stretch' : 'center'}>
      <Button size="small" tone="neutral" onClick={() => setDetailId(incident.id)} sx={actionStyle}>{t('statusPage.details')}</Button>
      <Button size="small" tone="secondary" onClick={() => acknowledgeIncident(incident)}
        disabled={incident.status === 'Acknowledged' || acknowledge.isPending}
        loading={acknowledge.isPending && acknowledge.variables?.id === incident.id} sx={actionStyle}>{t('statusPage.acknowledge')}</Button>
      <Button size="small" tone="danger" onClick={() => openResolution(incident)} disabled={resolve.isPending} sx={actionStyle}>{t('statusPage.resolve')}</Button>
    </Stack>;
  };

  if (status.isLoading && !data) return wrap(<LocalizedLoadingState />);
  if (status.error && !data) {
    return wrap(<LocalizedErrorState message={localizedOpsErrorMessage(status.error, t)} onRetry={() => void status.refetch()} />);
  }

  return wrap(<Stack spacing={2.5}>
    <PageHeader title={t('statusPage.title')} description={t('statusPage.description')}
      meta={<Stack direction="row" spacing={1.5} wrap>
        {freshness ? <>
          <Text variant="caption">{t('statusPage.snapshotAt', { time: freshness.snapshotAt ? format.dateTime(freshness.snapshotAt) : t('common.unknown') })}</Text>
          <Text variant="caption">{t('statusPage.lastRefreshedAt', { time: freshness.lastRefreshedAt ? format.dateTime(freshness.lastRefreshedAt) : t('common.unknown') })}</Text>
          <Text variant="caption">{t('statusPage.generatedAt', { time: format.dateTime(freshness.generatedAt) })}</Text>
        </> : null}
        {operational && !canWrite ? <Text variant="caption">{t('statusPage.readOnly')}</Text> : null}
      </Stack>}
      actions={operational && canWrite ? <Button onClick={() => {
        refreshIntent.current = intentFor(refreshIntent.current, 'refresh');
        refreshStatus.mutate();
      }} loading={refreshStatus.isPending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.refreshHealth')}</Button> : undefined} />
    {status.error ? <LocalizedErrorState stale={stale} message={stale
      ? t('statusPage.staleSnapshot', { message: localizedOpsErrorMessage(status.error, t) })
      : localizedOpsErrorMessage(status.error, t)} onRetry={() => void status.refetch()} /> : null}
    {successMessage ? <StatusChip label={successMessage} tone="success" /> : null}
    {mutationError && !publishOpen && !resolutionTarget ? <LocalizedErrorState message={localizedOpsErrorMessage(mutationError, t)} /> : null}
    <Grid columns={3}>
      <MetricCard label={t('statusPage.overallStatus')} icon="platform" tone={overallTone === 'neutral' ? 'default' : overallTone}
        value={<StatusChip label={stale ? t('statusPage.staleUnknown') : data ? domainLabel(data.overall_status) : domainLabel('unknown')} tone={overallTone} />} />
      <MetricCard label={t('statusPage.componentsTitle')} icon="components"
        value={data ? localizedCount(t, format, 'statusPage.componentCount', data.components.length) : t('common.unknown')} />
      <MetricCard label={t('statusPage.incidentsTitle')} icon="notification" tone={incidentTone}
        value={operational ? incidents.data ? localizedCount(t, format, 'statusPage.incidentCount', incidents.data.matched_total) : t('common.unknown')
          : data ? localizedCount(t, format, 'statusPage.incidentCount', data.incidents.length) : t('common.unknown')} />
    </Grid>
    <Grid columns={2}>
      <Card title={t('statusPage.componentsTitle')}>
        {!data?.components.length ? <EmptyState title={t('statusPage.noComponentsTitle')} description={t('statusPage.noComponentsDescription')} /> : null}
        {data?.components.length ? <DataTable rows={data.components} getRowId={row => row.name} emptyTitle={t('common.noRecords')} density="compact" minWidth={520}
          ariaLabel={t('statusPage.componentsTitle')} loadingLabel={t('common.loadingData')} columns={[
          { id: 'name', header: t('statusPage.component'), render: row => <Text variant="bodyStrong">{row.name}</Text> },
          { id: 'status', header: t('statusPage.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={platformStatusTone(row.status, { stale, snapshotAt: row.checkedAt })} /> },
          { id: 'latency', header: t('statusPage.latency'), render: row => row.latencyMs == null ? t('common.unknown') : format.duration(row.latencyMs, 'millisecond') },
          { id: 'checked', header: t('statusPage.checkedAt'), render: row => row.checkedAt ? format.dateTime(row.checkedAt) : t('common.unknown') },
          { id: 'message', header: t('statusPage.message'), render: row => row.message }
        ]} /> : null}
      </Card>
      <div id="incidents">
      <Card title={t('statusPage.incidentsTitle')}>
        {operational && incidents.error ? <LocalizedErrorState inline stale={Boolean(incidents.data)} message={localizedOpsErrorMessage(incidents.error, t)} onRetry={() => void incidents.refetch()} /> : null}
        {operational && incidents.isLoading && !incidents.data ? <LocalizedLoadingState inline /> : null}
        {!operational && !publicRows.length ? <EmptyState title={t('statusPage.noIncidentsTitle')} description={t('statusPage.noIncidentsDescription')} /> : null}
        {operational && !incidents.isLoading && !incidents.error && !operationalRows.length ? <EmptyState title={t('statusPage.noIncidentsTitle')} description={t('statusPage.noIncidentsDescription')} /> : null}
        {!operational && publicRows.length ? isMobile ? <div data-testid="status-mobile-incidents"><Stack spacing={1.5}>
          {publicRows.map(incident => <Card key={incident.id} padding="small">
            <Stack spacing={1}>
              <Text variant="bodyStrong">{incident.title}</Text>
              <Stack direction="row" spacing={1} wrap><StatusChip label={domainLabel(incident.severity)} tone={incident.severity === 'SEV1' ? 'error' : 'warning'} /><StatusChip label={domainLabel(incident.status)} tone={incident.status === 'Resolved' ? 'success' : 'warning'} /></Stack>
              <Text variant="body">{incident.message}</Text>
              <Text variant="caption">{format.dateTime(incident.startedAt)}</Text>
            </Stack>
          </Card>)}
        </Stack></div> : <DataTable rows={publicRows} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" minWidth={620}
          ariaLabel={t('statusPage.incidentsTitle')} loadingLabel={t('common.loadingData')} columns={[
          { id: 'title', header: t('statusPage.incident'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{row.title}</Text><Text variant="caption">{format.dateTime(row.startedAt)}</Text></Stack> },
          { id: 'severity', header: t('statusPage.severity'), render: row => <Stack direction="row" spacing={0.5} wrap><StatusChip label={domainLabel(row.severity)} tone={row.severity === 'SEV1' ? 'error' : 'warning'} /><StatusChip label={domainLabel(row.status)} tone={row.status === 'Resolved' ? 'success' : 'warning'} /></Stack> },
          { id: 'message', header: t('statusPage.message'), render: row => row.message }
        ]} /> : null}
        {operational && operationalRows.length ? isMobile ? <div data-testid="status-mobile-operational-incidents"><Stack spacing={1.5}>
          {operationalRows.map(incident => <Card key={incident.id} padding="small">
            <Stack spacing={1}>
              <Stack direction="row" spacing={1} wrap><StatusChip label={domainLabel(incident.severity)} tone={incident.severity === 'SEV1' ? 'error' : 'warning'} /><StatusChip label={domainLabel(incident.status)} tone={incident.status === 'Resolved' ? 'success' : 'warning'} /></Stack>
              <Text variant="bodyStrong">{incident.title}</Text>
              <Text variant="body">{incident.public_impact ?? incident.message}</Text>
              <DetailList dense columns={2} items={[
                { label: t('statusPage.commanderLabel'), value: incident.commander },
                { label: t('statusPage.ownerLabel'), value: incident.owner },
                { label: t('statusPage.started'), value: format.dateTime(incident.startedAt) }
              ]} />
              {operationalActions(incident, true)}
            </Stack>
          </Card>)}
        </Stack></div> : <DataTable rows={operationalRows} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" minWidth={900}
          ariaLabel={t('statusPage.incidentsTitle')} loadingLabel={t('common.loadingData')} columns={[
          { id: 'title', header: t('statusPage.incident'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{row.title}</Text><Text variant="caption">{format.dateTime(row.startedAt)}</Text></Stack> },
          { id: 'severity', header: t('statusPage.severity'), render: row => <Stack direction="row" spacing={0.5} wrap><StatusChip label={domainLabel(row.severity)} tone={row.severity === 'SEV1' ? 'error' : 'warning'} /><StatusChip label={domainLabel(row.status)} tone={row.status === 'Resolved' ? 'success' : 'warning'} /></Stack> },
          { id: 'impact', header: t('statusPage.publicImpactLabel'), render: row => row.public_impact ?? '—' },
          { id: 'commander', header: t('statusPage.commanderLabel'), render: row => row.commander },
          { id: 'owner', header: t('statusPage.ownerLabel'), render: row => row.owner },
          ...(canWrite ? [{ id: 'actions', header: t('statusPage.actions'), render: (row: PlatformIncident) => operationalActions(row) }] : [])
        ]} /> : null}
        {operational ? <Stack direction={isMobile ? 'column' : 'row'} spacing={1} sx={{ justifyContent: 'space-between', pt: 1 }}>
          <Button tone="neutral" disabled={!pagination.hasPrevious || incidents.isFetching} onClick={pagination.previousPage} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.previous')}</Button>
          <Text variant="caption">{t('statusPage.page', { page: pagination.page })}</Text>
          <Button tone="neutral" disabled={!incidents.data?.next_cursor || incidents.isFetching} onClick={() => pagination.nextPage(incidents.data?.next_cursor ?? null)} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.next')}</Button>
        </Stack> : null}
      </Card>
      </div>
    </Grid>
    {operational && canWrite ? <Card title={t('statusPage.publishTitle')}>
      <Grid columns={3}>
        <FormField label={t('statusPage.titleLabel')} required>
          <TextInput value={draft.title} disabled={createIncident.isPending} onChange={value => updateDraft('title', value)} inputProps={{ 'aria-label': t('statusPage.titleAria') }} />
        </FormField>
        <FormField label={t('statusPage.severityLabel')} required>
          <Select label={t('statusPage.severityLabel')} value={draft.severity} disabled={createIncident.isPending} onChange={value => updateDraft('severity', value)}
            options={['SEV1', 'SEV2', 'SEV3', 'SEV4'].map(value => ({ value, label: domainLabel(value) }))} />
        </FormField>
        <FormField label={t('statusPage.ownerLabel')} required>
          <TextInput value={draft.owner} disabled={createIncident.isPending} onChange={value => updateDraft('owner', value)} inputProps={{ 'aria-label': t('statusPage.ownerAria') }} />
        </FormField>
        <FormField label={t('statusPage.internalMessageLabel')} required>
          <TextInput value={draft.message} disabled={createIncident.isPending} onChange={value => updateDraft('message', value)} multiline minRows={3} inputProps={{ 'aria-label': t('statusPage.messageAria') }} />
        </FormField>
        <FormField label={t('statusPage.publicImpactLabel')} required hint={t('statusPage.publicImpactHint')}>
          <TextInput value={draft.public_impact} disabled={createIncident.isPending} onChange={value => updateDraft('public_impact', value)} multiline minRows={3} inputProps={{ 'aria-label': t('statusPage.publicImpactAria') }} />
        </FormField>
        <FormField label={t('statusPage.commanderLabel')} required>
          <TextInput value={draft.commander} disabled={createIncident.isPending} onChange={value => updateDraft('commander', value)} inputProps={{ 'aria-label': t('statusPage.commanderAria') }} />
        </FormField>
      </Grid>
      <Button tone="danger" onClick={openPublishPreview}
        disabled={!draft.title.trim() || !draft.message.trim() || !draft.public_impact.trim() || !draft.commander.trim() || !draft.owner.trim() || createIncident.isPending}
        sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.previewPublish')}</Button>
    </Card> : null}
    {publishOpen ? <IncidentPublishPreview draft={draft} pending={createIncident.isPending} error={createIncident.error} onClose={() => setPublishOpen(false)} onConfirm={confirmPublish} /> : null}
    {resolutionTarget ? <IncidentResolutionDialog incident={resolutionTarget} pending={resolve.isPending} error={resolve.error} onClose={() => setResolutionTarget(null)} onConfirm={confirmResolution} /> : null}
    {detailId && detail ? <IncidentDetailDialog incident={detail} canWrite={canWrite} acknowledgePending={acknowledge.isPending}
      onClose={() => setDetailId(null)} onAcknowledge={() => acknowledgeIncident(detail)} onResolve={() => openResolution(detail)} /> : null}
    {detailId && incidentDetail.error && !detail ? <OperationsDialog open title={t('statusPage.detailTitle')} onClose={() => setDetailId(null)}
      actions={<Button tone="neutral" onClick={() => setDetailId(null)}>{t('common.cancel')}</Button>}>
      <LocalizedErrorState message={localizedOpsErrorMessage(incidentDetail.error, t)} onRetry={() => void incidentDetail.refetch()} />
    </OperationsDialog> : null}
  </Stack>);
}
