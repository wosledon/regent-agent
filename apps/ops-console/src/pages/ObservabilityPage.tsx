import { useRef, useState } from 'react';
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import {
  Button, Card, ConfirmDialog, DataTable, DetailList, EmptyState, FreshnessBadge,
  Grid, MetricCard, PageHeader, ScrollRegion, SegmentedControl, Stack, StatusChip, Text
} from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { OperationsDialog } from '../components/OperationsDialog';
import { SloEditorDialog } from '../components/observability/SloEditorDialog';
import { AlertDetailDialog, AlertResolutionDialog, SilenceDialog } from '../components/observability/AlertDialogs';
import { AlertList, SilenceList, SloDefinitionList } from '../components/observability/ObservabilityLists';
import { ObservabilityLoadMore } from '../components/observability/ObservabilityLoadMore';
import {
  api, createWriteIntent, type AlertRecord, type AlertSilenceRecord,
  type SloDefinition, type SloEvaluation, type SloUpsertRequest, type WriteIntent
} from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { localizedCount } from '../lib/localizedCount';
import {
  evaluationTone, isActiveSilence, sloRequestFromDraft, timestampFreshness,
  type SloDraft
} from '../lib/observabilityPresentation';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';
import { useHashSectionScroll } from '../lib/useHashSectionScroll';

interface KeyedIntent {
  key: string;
  intent: WriteIntent;
}

function intentFor(current: KeyedIntent | null, key: string): KeyedIntent {
  return current?.key === key ? current : { key, intent: createWriteIntent() };
}

function isVersionConflict(error: unknown): boolean {
  return typeof error === 'object' && error !== null && 'status' in error && error.status === 412;
}

const listQuery = { limit: 100, sort: 'name', direction: 'asc' } as const;
const alertQuery = { limit: 100, sort: 'updatedAt', direction: 'desc' } as const;
const silenceQuery = { limit: 100, sort: 'expiresAt', direction: 'asc' } as const;
type ObservabilityWorkspace = 'alerts' | 'slos' | 'telemetry' | 'history' | 'all';

function loadedItems<T>(pages: readonly { items: readonly T[] }[] | undefined): T[] {
  return pages?.flatMap(page => page.items) ?? [];
}

function hasNextPage(pages: readonly { next_cursor: string | null }[] | undefined): boolean {
  return Boolean(pages?.at(-1)?.next_cursor);
}

export function ObservabilityPage({ operatorId, canWrite = false }: { operatorId: string; canWrite?: boolean }) {
  const { t } = useTranslation();
  const location = useLocation();
  const navigate = useNavigate();
  const requestedWorkspace = new URLSearchParams(location.search).get('workspace');
  const hashWorkspace = location.hash === '#slos' ? 'slos' : location.hash === '#alerts' ? 'alerts' : location.hash === '#telemetry' ? 'telemetry' : location.hash === '#history' ? 'history' : undefined;
  const workspace: ObservabilityWorkspace = hashWorkspace ?? (requestedWorkspace === 'slos' || requestedWorkspace === 'telemetry' || requestedWorkspace === 'history' || requestedWorkspace === 'all' || requestedWorkspace === 'alerts' ? requestedWorkspace : 'alerts');
  const showAll = workspace === 'all';
  const changeWorkspace = (value: ObservabilityWorkspace) => {
    const next = new URLSearchParams(location.search);
    next.set('workspace', value);
    navigate({ pathname: location.pathname, search: next.toString(), hash: value === 'all' ? '' : `#${value}` }, { replace: true });
  };
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const queryClient = useQueryClient();
  const profileKey = opsQueryKeys.observability(operatorId);
  const elasticsearchKey = opsQueryKeys.elasticsearch(operatorId);
  const slosKey = opsQueryKeys.sloDefinitionsPage(operatorId);
  const evaluationsKey = opsQueryKeys.sloEvaluationsPage(operatorId);
  const alertsKey = opsQueryKeys.alertsPage(operatorId);
  const silencesKey = opsQueryKeys.silencesPage(operatorId);
  const profile = useQuery({
    queryKey: profileKey, queryFn: api.observability, refetchInterval: opsPollingIntervals.observability,
    refetchIntervalInBackground: false
  });
  const elasticsearch = useQuery({
    queryKey: elasticsearchKey, queryFn: api.elasticsearch, refetchInterval: opsPollingIntervals.elasticsearch,
    refetchIntervalInBackground: false
  });
  const slos = useInfiniteQuery({
    queryKey: slosKey,
    queryFn: ({ pageParam }) => api.listSlos({ ...listQuery, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: page => page.next_cursor ?? undefined,
    refetchInterval: opsPollingIntervals.observability,
    refetchIntervalInBackground: false,
    placeholderData: keepPreviousData
  });
  const evaluations = useInfiniteQuery({
    queryKey: evaluationsKey,
    queryFn: ({ pageParam }) => api.evaluateSlos({ ...listQuery, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: page => page.next_cursor ?? undefined,
    refetchInterval: opsPollingIntervals.evaluations,
    refetchIntervalInBackground: false,
    placeholderData: keepPreviousData
  });
  const alerts = useInfiniteQuery({
    queryKey: alertsKey,
    queryFn: ({ pageParam }) => api.alerts({ ...alertQuery, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: page => page.next_cursor ?? undefined,
    refetchInterval: opsPollingIntervals.alerts,
    refetchIntervalInBackground: false,
    placeholderData: keepPreviousData
  });
  const silences = useInfiniteQuery({
    queryKey: silencesKey,
    queryFn: ({ pageParam }) => api.silences({ ...silenceQuery, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: page => page.next_cursor ?? undefined,
    refetchInterval: opsPollingIntervals.silences,
    refetchIntervalInBackground: false,
    placeholderData: keepPreviousData
  });
  useHashSectionScroll(`${alerts.dataUpdatedAt}:${slos.dataUpdatedAt}`);
  const [evaluateOpen, setEvaluateOpen] = useState(false);
  const [sloEditor, setSloEditor] = useState<{ definition?: SloDefinition } | null>(null);
  const [sloVersionConflict, setSloVersionConflict] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<SloDefinition | null>(null);
  const [deleteVersionConflict, setDeleteVersionConflict] = useState(false);
  const [reloadPending, setReloadPending] = useState(false);
  const [reloadError, setReloadError] = useState<unknown>(null);
  const [alertDetailId, setAlertDetailId] = useState<string | null>(null);
  const [resolutionTarget, setResolutionTarget] = useState<AlertRecord | null>(null);
  const [silenceTarget, setSilenceTarget] = useState<AlertRecord | null>(null);
  const [revokeTarget, setRevokeTarget] = useState<AlertSilenceRecord | null>(null);
  const evaluateIntent = useRef<KeyedIntent | null>(null);
  const sloIntent = useRef<KeyedIntent | null>(null);
  const deleteIntent = useRef<KeyedIntent | null>(null);
  const acknowledgeIntent = useRef<KeyedIntent | null>(null);
  const resolveIntent = useRef<KeyedIntent | null>(null);
  const silenceIntent = useRef<KeyedIntent | null>(null);
  const revokeIntent = useRef<KeyedIntent | null>(null);
  const alertDetail = useQuery({
    queryKey: opsQueryKeys.alertDetail(operatorId, alertDetailId ?? ''),
    queryFn: () => api.alert(alertDetailId ?? ''),
    enabled: Boolean(alertDetailId),
    refetchInterval: opsPollingIntervals.alerts
  });
  const invalidateAlertData = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: alertsKey }),
    queryClient.invalidateQueries({ queryKey: opsQueryKeys.alerts(operatorId) }),
    queryClient.invalidateQueries({ queryKey: evaluationsKey }),
    queryClient.invalidateQueries({ queryKey: silencesKey }),
    ...(alertDetailId ? [queryClient.invalidateQueries({ queryKey: opsQueryKeys.alertDetail(operatorId, alertDetailId) })] : [])
  ]);
  const evaluate = useMutation({
    mutationFn: () => api.evaluateSloSnapshot(listQuery, { idempotencyKey: (evaluateIntent.current ??= intentFor(null, 'evaluate')).intent.idempotencyKey }),
    onSuccess: data => {
      evaluateIntent.current = null;
      queryClient.setQueryData(evaluationsKey, { pages: [data], pageParams: [undefined] });
      setEvaluateOpen(false);
      return invalidateAlertData();
    }
  });
  const saveSlo = useMutation({
    mutationFn: ({ request, intent }: { request: SloUpsertRequest; intent: WriteIntent }) =>
      api.saveSlo(request, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      sloIntent.current = null;
      setSloVersionConflict(false);
      setSloEditor(null);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: slosKey }),
        queryClient.invalidateQueries({ queryKey: evaluationsKey })
      ]);
    },
    onError: error => { if (isVersionConflict(error)) setSloVersionConflict(true); }
  });
  const deleteSlo = useMutation({
    mutationFn: ({ definition, intent }: { definition: SloDefinition; intent: WriteIntent }) =>
      api.deleteSlo(definition.name, definition.version, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      deleteIntent.current = null;
      setDeleteVersionConflict(false);
      setDeleteTarget(null);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: slosKey }),
        queryClient.invalidateQueries({ queryKey: evaluationsKey })
      ]);
    },
    onError: error => { if (isVersionConflict(error)) setDeleteVersionConflict(true); }
  });
  const acknowledge = useMutation({
    mutationFn: ({ alert, intent }: { alert: AlertRecord; intent: WriteIntent }) =>
      api.acknowledgeAlert(alert.id, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => { acknowledgeIntent.current = null; await invalidateAlertData(); }
  });
  const resolve = useMutation({
    mutationFn: ({ alert, resolution, intent }: { alert: AlertRecord; resolution: string; intent: WriteIntent }) =>
      api.resolveAlert(alert.id, resolution, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      resolveIntent.current = null;
      setResolutionTarget(null);
      await invalidateAlertData();
    }
  });
  const silence = useMutation({
    mutationFn: ({ alert, reason, minutes, intent }: { alert: AlertRecord; reason: string; minutes: number; intent: WriteIntent }) =>
      api.silenceAlert(alert.fingerprint, reason, minutes, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      silenceIntent.current = null;
      setSilenceTarget(null);
      await invalidateAlertData();
    }
  });
  const revokeSilence = useMutation({
    mutationFn: ({ silence: value, intent }: { silence: AlertSilenceRecord; intent: WriteIntent }) =>
      api.revokeSilence(value.id, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      revokeIntent.current = null;
      setRevokeTarget(null);
      await invalidateAlertData();
    }
  });

  const definitions = loadedItems(slos.data?.pages);
  const evaluationRows = loadedItems(evaluations.data?.pages);
  const alertRows = loadedItems(alerts.data?.pages);
  const silenceRows = loadedItems(silences.data?.pages);
  const activeAlerts = alertRows.filter(alert => alert.status !== 'Resolved');
  const resolvedAlerts = alertRows.filter(alert => alert.status === 'Resolved');
  const activeSilences = silenceRows.filter(value => isActiveSilence(value));
  const silencedFingerprints = activeSilences.map(value => value.fingerprint);
  const alertsHaveNext = hasNextPage(alerts.data?.pages);
  const slosHaveNext = hasNextPage(slos.data?.pages);
  const evaluationsHaveNext = hasNextPage(evaluations.data?.pages);
  const silencesHaveNext = hasNextPage(silences.data?.pages);
  const alertsTotal = alerts.data?.pages[0]?.matched_total ?? 0;
  const slosTotal = slos.data?.pages[0]?.matched_total ?? 0;
  const evaluationsTotal = evaluations.data?.pages[0]?.matched_total ?? 0;
  const silencesTotal = silences.data?.pages[0]?.matched_total ?? 0;
  const detail = alertDetail.data;
  const openSloEditor = (definition?: SloDefinition) => {
    saveSlo.reset();
    setSloVersionConflict(false);
    setSloEditor({ definition });
  };
  const saveSloDraft = (draft: SloDraft) => {
    if (!sloEditor) return;
    const request = sloRequestFromDraft(draft, sloEditor.definition);
    const key = JSON.stringify(request);
    sloIntent.current = intentFor(sloIntent.current, key);
    saveSlo.mutate({ request, intent: sloIntent.current.intent });
  };
  const openDelete = (definition: SloDefinition) => {
    deleteSlo.reset();
    setDeleteVersionConflict(false);
    setDeleteTarget(definition);
  };
  const confirmDelete = () => {
    if (!deleteTarget) return;
    const key = `delete:${deleteTarget.name}:${deleteTarget.version}`;
    deleteIntent.current = intentFor(deleteIntent.current, key);
    deleteSlo.mutate({ definition: deleteTarget, intent: deleteIntent.current.intent });
  };
  const reloadLatestSlo = async (name: string, target: 'edit' | 'delete') => {
    setReloadPending(true);
    setReloadError(null);
    try {
      const latest = await api.getSlo(name);
      if (target === 'edit') {
        setSloEditor(current => current ? { ...current, definition: latest } : current);
        setSloVersionConflict(false);
        saveSlo.reset();
      } else {
        setDeleteTarget(latest);
        setDeleteVersionConflict(false);
        deleteSlo.reset();
      }
      await queryClient.invalidateQueries({ queryKey: slosKey });
    } catch (error) {
      setReloadError(error);
    } finally {
      setReloadPending(false);
    }
  };
  const acknowledgeAlert = (alert: AlertRecord) => {
    const key = `acknowledge:${alert.id}`;
    acknowledgeIntent.current = intentFor(acknowledgeIntent.current, key);
    acknowledge.mutate({ alert, intent: acknowledgeIntent.current.intent });
  };
  const openResolution = (alert: AlertRecord) => {
    resolve.reset();
    setResolutionTarget(alert);
  };
  const confirmResolution = (resolution: string) => {
    if (!resolutionTarget) return;
    const key = `${resolutionTarget.id}:${resolution}`;
    resolveIntent.current = intentFor(resolveIntent.current, key);
    resolve.mutate({ alert: resolutionTarget, resolution, intent: resolveIntent.current.intent });
  };
  const openSilence = (alert: AlertRecord) => {
    if (silencedFingerprints.includes(alert.fingerprint)) return;
    silence.reset();
    setSilenceTarget(alert);
  };
  const confirmSilence = (reason: string, minutes: number) => {
    if (!silenceTarget) return;
    const key = `${silenceTarget.fingerprint}:${reason}:${minutes}`;
    silenceIntent.current = intentFor(silenceIntent.current, key);
    silence.mutate({ alert: silenceTarget, reason, minutes, intent: silenceIntent.current.intent });
  };
  const openRevoke = (value: AlertSilenceRecord) => {
    revokeSilence.reset();
    setRevokeTarget(value);
  };
  const confirmRevoke = () => {
    if (!revokeTarget) return;
    const key = `revoke:${revokeTarget.id}`;
    revokeIntent.current = intentFor(revokeIntent.current, key);
    revokeSilence.mutate({ silence: revokeTarget, intent: revokeIntent.current.intent });
  };
  const evaluationLabel = (evaluation: SloEvaluation) => evaluation.passed == null || evaluation.actual == null || evaluation.errorBudgetRemaining == null || evaluation.status === 'Unknown'
    ? domainLabel('Unknown') : domainLabel(evaluation.passed ? 'Passed' : 'Failed');
  const numericOrMissing = (value: number | null, percent = false) => value == null ? t('common.notProvided') : percent ? format.percent(value, { maximumFractionDigits: 2 }) : format.number(value);
  const successMessages = [
    revokeSilence.isSuccess ? t('observabilityPage.silenceRevoked') : null,
    silence.isSuccess ? t('observabilityPage.silenceSuccess', { duration: format.duration(silence.variables?.minutes ?? 0, 'minute') }) : null,
    resolve.isSuccess ? t('observabilityPage.resolveSuccess') : null,
    acknowledge.isSuccess ? t('observabilityPage.acknowledgeSuccess') : null,
    deleteSlo.isSuccess ? t('observabilityPage.sloDeleted') : null,
    saveSlo.isSuccess ? t('observabilityPage.sloSaved') : null,
    evaluate.isSuccess ? t('observabilityPage.evaluateSuccess') : null
  ].filter((message): message is string => Boolean(message));
  const mutationError = evaluate.error ?? saveSlo.error ?? deleteSlo.error
    ?? acknowledge.error ?? resolve.error ?? silence.error ?? revokeSilence.error;
  const alertCount = alerts.data ? localizedCount(t, format, 'observabilityPage.loadedAlertCount', activeAlerts.length)
    : alerts.isLoading ? t('common.loading') : t('common.unknown');
  const alertTone = activeAlerts.some(alert => alert.level === 'L3' || alert.level === 'L4') ? 'error'
    : activeAlerts.length ? 'warning' : alertsHaveNext ? 'default' : 'success';
  const elasticValue = elasticsearch.isLoading ? t('common.loading')
    : elasticsearch.data ? format.number(elasticsearch.data.indices.length) : t('common.unknown');
  const profileLoadedAt = profile.dataUpdatedAt ? format.dateTime(new Date(profile.dataUpdatedAt)) : t('common.never');
  const evaluationsContent = () => {
    if (evaluations.isLoading && !evaluations.data) return <LocalizedLoadingState />;
    if (evaluations.error && !evaluations.data) return <LocalizedErrorState message={localizedOpsErrorMessage(evaluations.error, t)} onRetry={() => void evaluations.refetch()} />;
    if (!evaluationRows.length) return <EmptyState title={t('observabilityPage.noEvaluationsTitle')} description={t('observabilityPage.noEvaluationsDescription')} />;
    if (isMobile) return <div data-testid="evaluations-mobile-list"><Stack spacing={1.5}>
      {evaluationRows.map(evaluation => <Card key={evaluation.name} padding="small"><Stack spacing={1}>
        <Stack direction="row" spacing={1} wrap><Text variant="bodyStrong">{evaluation.name}</Text><StatusChip label={evaluationLabel(evaluation)} tone={evaluationTone(evaluation)} /></Stack>
        <DetailList dense columns={2} items={[
          { label: t('observabilityPage.actual'), value: numericOrMissing(evaluation.actual, true) },
          { label: t('observabilityPage.target'), value: numericOrMissing(evaluation.target, true) },
          { label: t('observabilityPage.errorBudget'), value: numericOrMissing(evaluation.errorBudgetRemaining, true) },
          { label: t('observabilityPage.level'), value: domainLabel(evaluation.level) },
          { label: t('observabilityPage.samples'), value: t('observabilityPage.samplesValue', { actual: format.number(evaluation.sampleCount), minimum: format.number(evaluation.minimumSampleCount) }) },
          { label: t('observabilityPage.evaluatedAt'), value: evaluation.evaluated_at ? format.dateTime(evaluation.evaluated_at) : t('common.never') }
        ]} />
        <StatusChip label={evaluation.alertSynchronized ? t('observabilityPage.alertSynchronized') : t('observabilityPage.alertNotSynchronized')}
          tone={evaluation.alertSynchronized ? 'success' : 'warning'} />
      </Stack></Card>)}
    </Stack></div>;
    return <DataTable rows={evaluationRows} getRowId={row => row.name} emptyTitle={t('common.noRecords')} density="compact" minWidth={1180}
      ariaLabel={t('observabilityPage.evaluationsTitle')} loadingLabel={t('common.loadingData')} columns={[
      { id: 'name', header: t('observabilityPage.slo'), render: row => <Text variant="bodyStrong">{row.name}</Text> },
      { id: 'actual', header: t('observabilityPage.actual'), render: row => numericOrMissing(row.actual, true) },
      { id: 'target', header: t('observabilityPage.target'), render: row => numericOrMissing(row.target, true) },
      { id: 'budget', header: t('observabilityPage.errorBudget'), render: row => numericOrMissing(row.errorBudgetRemaining, true) },
      { id: 'status', header: t('observabilityPage.status'), render: row => <StatusChip label={evaluationLabel(row)} tone={evaluationTone(row)} /> },
      { id: 'level', header: t('observabilityPage.level'), render: row => domainLabel(row.level) },
      { id: 'samples', header: t('observabilityPage.samples'), render: row => t('observabilityPage.samplesValue', { actual: format.number(row.sampleCount), minimum: format.number(row.minimumSampleCount) }) },
      { id: 'evaluated', header: t('observabilityPage.evaluatedAt'), render: row => row.evaluated_at ? format.dateTime(row.evaluated_at) : t('common.never') },
      { id: 'sync', header: t('observabilityPage.alertSync'), render: row => <StatusChip label={row.alertSynchronized ? t('observabilityPage.alertSynchronized') : t('observabilityPage.alertNotSynchronized')} tone={row.alertSynchronized ? 'success' : 'warning'} /> }
    ]} />;
  };

  return <Stack spacing={2.5}>
    <PageHeader title={t('observabilityPage.title')} description={t('observabilityPage.description')}
      meta={!canWrite ? <Text variant="caption">{t('observabilityPage.readOnly')}</Text> : undefined} />
    {successMessages.length || mutationError ? <Stack direction="row" spacing={1} wrap alignItems="center">
      {successMessages.map(message => <StatusChip key={message} label={message} tone="success" />)}
      {mutationError && !evaluateOpen && !sloEditor && !deleteTarget && !resolutionTarget && !silenceTarget && !revokeTarget
        ? <LocalizedErrorState inline message={localizedOpsErrorMessage(mutationError, t)} /> : null}
    </Stack> : null}
    <Grid columns={4}>
      <MetricCard label={t('observabilityPage.alertsTitle')} value={alertCount} icon="notification" tone={alertTone} />
      <MetricCard label={t('observabilityPage.sloTitle')} icon="evaluation"
        value={slos.data ? localizedCount(t, format, 'observabilityPage.sloCount', slosTotal) : slos.isLoading ? t('common.loading') : t('common.unknown')} />
      <MetricCard label={t('observabilityPage.elasticTitle')} value={elasticValue} hint={t('observabilityPage.index')} icon="database"
        tone={elasticsearch.data ? elasticsearch.data.reachable ? 'success' : 'error' : 'default'} />
      <MetricCard label={t('observabilityPage.telemetryTitle')} value={profile.data ? domainLabel(profile.data.mode) : profile.isLoading ? t('common.loading') : t('common.unknown')} icon="observability" />
    </Grid>
    <SegmentedControl value={workspace} ariaLabel={t('observabilityPage.title')} onChange={changeWorkspace} options={[
      { value: 'alerts', label: t('observabilityPage.alertsTitle') },
      { value: 'slos', label: t('observabilityPage.sloTitle') },
      { value: 'telemetry', label: t('observabilityPage.telemetryTitle') },
      { value: 'history', label: t('observabilityPage.resolvedAlertsTitle') },
      { value: 'all', label: t('common.all') }
    ]} />

    {workspace === 'alerts' || showAll ? <div id="alerts">
    <Card title={t('observabilityPage.alertsTitle')} footer={alerts.data ? <Stack spacing={1}>
      <Stack direction="row" spacing={1} wrap>
        <FreshnessBadge freshness={timestampFreshness(alerts.data.pages[0].snapshot_at)} label={t(`observabilityPage.freshness.${timestampFreshness(alerts.data.pages[0].snapshot_at)}`)} />
        <Text variant="caption">{t('observabilityPage.alertsSnapshotAt', { time: format.dateTime(alerts.data.pages[0].snapshot_at) })}</Text>
      </Stack>
      <ObservabilityLoadMore summary={t('observabilityPage.loadedPagesSummary', { shown: format.number(alertRows.length), matched: format.number(alertsTotal) })}
        hasNext={alertsHaveNext} isFetching={alerts.isFetching} isMobile={isMobile} onLoadMore={() => void alerts.fetchNextPage()} />
    </Stack> : undefined}>
      {alerts.error ? <LocalizedErrorState inline stale={Boolean(alerts.data)} message={localizedOpsErrorMessage(alerts.error, t)} onRetry={() => void alerts.refetch()} /> : null}
      {alerts.isLoading && !alerts.data ? <LocalizedLoadingState /> : null}
      {alerts.data && !activeAlerts.length ? <EmptyState title={t(alertsHaveNext ? 'observabilityPage.noActiveAlertsLoadedTitle' : 'observabilityPage.noActiveAlertsTitle')}
        description={t(alertsHaveNext ? 'observabilityPage.noActiveAlertsLoadedDescription' : 'observabilityPage.noActiveAlertsDescription')} /> : null}
      {activeAlerts.length ? <ScrollRegion maxHeight={isMobile ? 360 : 400}><AlertList alerts={activeAlerts} canWrite={canWrite} isMobile={isMobile} silencedFingerprints={silencedFingerprints}
        acknowledgePendingId={acknowledge.isPending ? acknowledge.variables?.alert.id : undefined}
        resolvePendingId={resolve.isPending ? resolve.variables?.alert.id : undefined}
        onDetails={alert => setAlertDetailId(alert.id)} onAcknowledge={acknowledgeAlert} onResolve={openResolution} onSilence={openSilence} /></ScrollRegion> : null}
    </Card>
    </div> : null}

    {workspace === 'history' || showAll ? <Card title={t('observabilityPage.resolvedAlertsTitle')} description={t('observabilityPage.resolvedAlertsDescription')}>
      {resolvedAlerts.length ? <ScrollRegion maxHeight={560}><AlertList alerts={resolvedAlerts} canWrite={false} isMobile={isMobile} silencedFingerprints={silencedFingerprints}
        onDetails={alert => setAlertDetailId(alert.id)} onAcknowledge={acknowledgeAlert} onResolve={openResolution} onSilence={openSilence} /></ScrollRegion> :
        <EmptyState title={t(alertsHaveNext ? 'observabilityPage.noResolvedAlertsLoadedTitle' : 'observabilityPage.noResolvedAlertsTitle')}
          description={t(alertsHaveNext ? 'observabilityPage.noResolvedAlertsLoadedDescription' : 'observabilityPage.noResolvedAlertsDescription')} />}
    </Card> : null}

    {workspace === 'slos' || showAll ? <Grid columns={workspace === 'slos' ? 2 : 1} alignItems="start">
    <div id="slos">
    <Card title={t('observabilityPage.sloTitle')} action={canWrite ? <Button tone="secondary" onClick={() => openSloEditor()}
      fullWidthOnMobile>{t('observabilityPage.createSlo')}</Button> : undefined}
      footer={slos.data ? <ObservabilityLoadMore summary={t('observabilityPage.loadedPagesSummary', { shown: format.number(definitions.length), matched: format.number(slosTotal) })}
        hasNext={slosHaveNext} isFetching={slos.isFetching} isMobile={isMobile} onLoadMore={() => void slos.fetchNextPage()} /> : undefined}>
      {slos.error ? <LocalizedErrorState inline stale={Boolean(slos.data)} message={localizedOpsErrorMessage(slos.error, t)} onRetry={() => void slos.refetch()} /> : null}
      {slos.isLoading && !slos.data ? <LocalizedLoadingState /> : null}
      {slos.data || (!slos.isLoading && !slos.error) ? <ScrollRegion maxHeight={640}><SloDefinitionList definitions={definitions} canWrite={canWrite} isMobile={isMobile}
        pendingName={saveSlo.isPending || deleteSlo.isPending ? sloEditor?.definition?.name ?? deleteTarget?.name : undefined}
        onEdit={openSloEditor} onDelete={openDelete} /></ScrollRegion> : null}
    </Card>
    </div>

    <Card title={t('observabilityPage.evaluationsTitle')} action={canWrite ? <Button tone="primary" onClick={() => { evaluate.reset(); setEvaluateOpen(true); }}
      fullWidthOnMobile>{t('observabilityPage.evaluate')}</Button> : undefined}
      footer={evaluations.data ? <Stack spacing={1}>
        <Stack direction="row" spacing={1} wrap>
          <FreshnessBadge freshness={timestampFreshness(evaluations.data.pages[0].snapshot_at)} label={t(`observabilityPage.freshness.${timestampFreshness(evaluations.data.pages[0].snapshot_at)}`)} />
          <Text variant="caption">{t('observabilityPage.evaluationSnapshotAt', { time: format.dateTime(evaluations.data.pages[0].snapshot_at) })}</Text>
        </Stack>
        <ObservabilityLoadMore summary={t('observabilityPage.loadedPagesSummary', { shown: format.number(evaluationRows.length), matched: format.number(evaluationsTotal) })}
          hasNext={evaluationsHaveNext} isFetching={evaluations.isFetching} isMobile={isMobile} onLoadMore={() => void evaluations.fetchNextPage()} />
      </Stack> : undefined}>
      {evaluations.error && evaluations.data ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(evaluations.error, t)} onRetry={() => void evaluations.refetch()} /> : null}
      <ScrollRegion maxHeight={640}>{evaluationsContent()}</ScrollRegion>
    </Card>
    </Grid> : null}

    {workspace === 'telemetry' || showAll ? <div id="telemetry"><Grid columns={2} alignItems="start">
      <Card title={t('observabilityPage.telemetryTitle')} footer={<Text variant="caption">{t('observabilityPage.profileLoadedAt', { time: profileLoadedAt })}</Text>}>
        {profile.error ? <LocalizedErrorState inline stale={Boolean(profile.data)} message={localizedOpsErrorMessage(profile.error, t)} onRetry={() => void profile.refetch()} /> : null}
        {profile.isLoading && !profile.data ? <LocalizedLoadingState /> : null}
        {profile.data ? <Stack spacing={2}>
          <Text variant="body">{t('observabilityPage.profileReadOnly')}</Text>
          <DetailList dense items={[
            { label: t('observabilityPage.modeLabel'), value: domainLabel(profile.data.mode) },
            { label: t('observabilityPage.serviceNameLabel'), value: profile.data.serviceName },
            { label: t('observabilityPage.metricIntervalLabel'), value: format.duration(profile.data.metricIntervalSeconds, 'second') },
            { label: t('observabilityPage.elasticEnabled'), value: profile.data.elasticEnabled ? t('common.yes') : t('common.no') }
          ]} />
        </Stack> : null}
      </Card>
      <Card title={t('observabilityPage.elasticTitle')} footer={elasticsearch.data ? <Stack direction="row" spacing={1} wrap>
        <FreshnessBadge freshness={timestampFreshness(elasticsearch.data.checkedAt)} label={t(`observabilityPage.freshness.${timestampFreshness(elasticsearch.data.checkedAt)}`)} />
        <Text variant="caption">{t('observabilityPage.elasticCheckedAt', { time: format.dateTime(elasticsearch.data.checkedAt) })}</Text>
      </Stack> : undefined}>
        {elasticsearch.error ? <LocalizedErrorState inline stale={Boolean(elasticsearch.data)} message={localizedOpsErrorMessage(elasticsearch.error, t)} onRetry={() => void elasticsearch.refetch()} /> : null}
        {elasticsearch.isLoading && !elasticsearch.data ? <LocalizedLoadingState /> : null}
        {elasticsearch.data ? <Stack spacing={2}>
          <Stack direction="row" spacing={1} wrap>
            <StatusChip label={domainLabel(elasticsearch.data.reachable ? 'Reachable' : 'Unreachable')} tone={elasticsearch.data.reachable ? 'success' : 'error'} />
            {elasticsearch.data.status ? <StatusChip label={domainLabel(elasticsearch.data.status)} tone={elasticsearch.data.status === 'green' ? 'success' : elasticsearch.data.status === 'yellow' ? 'warning' : 'error'} /> : null}
          </Stack>
          <DetailList dense columns={2} items={[
            { label: t('observabilityPage.cluster'), value: elasticsearch.data.clusterName ?? t('common.notProvided') },
            { label: t('observabilityPage.version'), value: elasticsearch.data.version ?? t('common.notProvided') },
            { label: t('observabilityPage.nodes'), value: elasticsearch.data.nodes == null ? t('common.notProvided') : format.number(elasticsearch.data.nodes) },
            { label: t('observabilityPage.activePrimaryShards'), value: elasticsearch.data.activePrimaryShards == null ? t('common.notProvided') : format.number(elasticsearch.data.activePrimaryShards) }
          ]} />
          {elasticsearch.data.error ? <Text color="error">{t('common.detailsUnavailable')}</Text> : null}
          {!elasticsearch.data.indices.length ? <EmptyState title={t('observabilityPage.noIndicesTitle')} description={t('observabilityPage.noIndicesDescription')} /> : null}
          {elasticsearch.data.indices.length ? <DataTable rows={elasticsearch.data.indices} getRowId={row => row.name} emptyTitle={t('common.noRecords')} density="compact" minWidth={520}
            ariaLabel={t('observabilityPage.elasticTitle')} loadingLabel={t('common.loadingData')} columns={[
            { id: 'name', header: t('observabilityPage.index'), render: row => row.name },
            { id: 'documents', header: t('observabilityPage.documents'), render: row => row.documents == null ? t('common.notProvided') : format.number(row.documents) },
            { id: 'size', header: t('observabilityPage.size'), render: row => row.storeSize ?? t('common.notProvided') }
          ]} /> : null}
        </Stack> : null}
      </Card>
    </Grid></div> : null}

    {workspace === 'history' || showAll ? <div id="history"><Card title={t('observabilityPage.silencesTitle')} footer={silences.data ? <Stack spacing={1}>
      <Text variant="caption">{t('observabilityPage.silencesSnapshotAt', { time: format.dateTime(silences.data.pages[0].snapshot_at) })}</Text>
      <ObservabilityLoadMore summary={t('observabilityPage.loadedSilenceSummary', { shown: format.number(activeSilences.length), matched: format.number(silencesTotal) })}
        hasNext={silencesHaveNext} isFetching={silences.isFetching} isMobile={isMobile} onLoadMore={() => void silences.fetchNextPage()} />
    </Stack> : undefined}>
      {silences.error ? <LocalizedErrorState inline stale={Boolean(silences.data)} message={localizedOpsErrorMessage(silences.error, t)} onRetry={() => void silences.refetch()} /> : null}
      {silences.isLoading && !silences.data ? <LocalizedLoadingState /> : null}
      {silences.data || (!silences.isLoading && !silences.error) ? <ScrollRegion maxHeight={560}><SilenceList silences={silenceRows} canWrite={canWrite} isMobile={isMobile} hasNext={silencesHaveNext}
        pendingId={revokeSilence.isPending ? revokeSilence.variables?.silence.id : undefined} onRevoke={openRevoke} /></ScrollRegion> : null}
    </Card></div> : null}

    <ConfirmDialog open={evaluateOpen} title={t('observabilityPage.evaluateTitle')} description={t('observabilityPage.evaluateConfirmation')}
      confirmLabel={t('observabilityPage.confirmEvaluate')} cancelLabel={t('common.cancel')} tone="primary" loading={evaluate.isPending}
      onClose={() => setEvaluateOpen(false)} onConfirm={() => evaluate.mutate()}>
      {evaluate.error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(evaluate.error, t)} /> : null}
    </ConfirmDialog>
    {sloEditor ? <SloEditorDialog definition={sloEditor.definition} pending={saveSlo.isPending} error={saveSlo.error}
      versionConflict={sloVersionConflict} reloadPending={reloadPending} onReload={() => void reloadLatestSlo(sloEditor.definition?.name ?? '', 'edit')}
      onClose={() => setSloEditor(null)} onSave={saveSloDraft} /> : null}
    {deleteTarget && !deleteVersionConflict ? <ConfirmDialog open title={t('observabilityPage.deleteSloTitle', { name: deleteTarget.name })}
      description={t('observabilityPage.deleteSloConfirmation', { name: deleteTarget.name, version: format.number(deleteTarget.version) })}
      confirmLabel={t('observabilityPage.delete')} cancelLabel={t('common.cancel')} tone="danger" loading={deleteSlo.isPending}
      onClose={() => setDeleteTarget(null)} onConfirm={confirmDelete}>
      {deleteSlo.error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(deleteSlo.error, t)} /> : null}
    </ConfirmDialog> : null}
    {deleteTarget && deleteVersionConflict ? <OperationsDialog open title={t('observabilityPage.deleteSloTitle', { name: deleteTarget.name })}
      onClose={() => setDeleteTarget(null)} actions={<>
        <Button tone="neutral" onClick={() => setDeleteTarget(null)}>{t('common.cancel')}</Button>
        <Button tone="primary" onClick={() => void reloadLatestSlo(deleteTarget.name, 'delete')} loading={reloadPending}>{t('observabilityPage.reloadLatest')}</Button>
      </>}>
      <LocalizedErrorState message={t('common.errors.versionConflict')} />
      {reloadError ? <LocalizedErrorState inline message={localizedOpsErrorMessage(reloadError, t)} /> : null}
    </OperationsDialog> : null}
    {resolutionTarget ? <AlertResolutionDialog alert={resolutionTarget} pending={resolve.isPending} error={resolve.error}
      onClose={() => setResolutionTarget(null)} onConfirm={confirmResolution} /> : null}
    {silenceTarget ? <SilenceDialog alert={silenceTarget} pending={silence.isPending} error={silence.error}
      onClose={() => setSilenceTarget(null)} onConfirm={confirmSilence} /> : null}
    <ConfirmDialog open={Boolean(revokeTarget)} title={t('observabilityPage.revokeSilenceTitle')}
      description={revokeTarget ? t('observabilityPage.revokeSilenceConfirmation', { fingerprint: revokeTarget.fingerprint, expires: format.dateTime(revokeTarget.expiresAt) }) : undefined}
      confirmLabel={t('observabilityPage.revokeSilence')} cancelLabel={t('common.cancel')} tone="danger" loading={revokeSilence.isPending}
      onClose={() => setRevokeTarget(null)} onConfirm={confirmRevoke}>
      {revokeSilence.error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(revokeSilence.error, t)} /> : null}
    </ConfirmDialog>
    {alertDetailId && detail ? <AlertDetailDialog alert={detail} canWrite={canWrite}
      acknowledgePending={acknowledge.isPending && acknowledge.variables?.alert.id === detail.id}
      resolvePending={resolve.isPending && resolve.variables?.alert.id === detail.id}
      onClose={() => setAlertDetailId(null)} onAcknowledge={() => acknowledgeAlert(detail)} onResolve={() => openResolution(detail)}
      onSilence={() => openSilence(detail)} /> : null}
    {alertDetailId && alertDetail.error && !detail ? <OperationsDialog open title={t('observabilityPage.detailTitle')} onClose={() => setAlertDetailId(null)}
      actions={<Button tone="neutral" onClick={() => setAlertDetailId(null)}>{t('common.cancel')}</Button>}>
      <LocalizedErrorState message={localizedOpsErrorMessage(alertDetail.error, t)} onRetry={() => void alertDetail.refetch()} />
    </OperationsDialog> : null}
  </Stack>;
}
