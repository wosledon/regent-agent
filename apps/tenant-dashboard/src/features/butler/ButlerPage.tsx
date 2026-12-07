import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ContentContainer, DetailList, FormField, FreshnessBadge, Grid,
  MetricCard, PageHeader, SectionHeader, SegmentedControl, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';

export function ButlerPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { access, canWriteTenant, canReadButlerReports, runWrite } = useTenantPermissions();
  const canReadReports = canReadButlerReports;
  const canAsk = access.authenticated && !access.restricted && access.sessionDataValid && access.capabilityDataValid;
  const reports = useQuery({ queryKey: ['butler-reports'], queryFn: api.butlerReports, enabled: canReadReports });
  const schedules = useQuery({ queryKey: ['butler-schedules'], queryFn: api.butlerSchedules });
  const [question, setQuestion] = useState(() => t('butlerPage.defaultQuestion'));
  const [answer, setAnswer] = useState<Awaited<ReturnType<typeof api.butlerAsk>> | null>(null);
  const [kind, setKind] = useState('Daily');
  const [frequency, setFrequency] = useState('Daily');
  const [view, setView] = useState<'reports' | 'schedules'>(() => canReadReports ? 'reports' : 'schedules');
  const invalidate = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: ['butler-reports'] }),
    queryClient.invalidateQueries({ queryKey: ['butler-schedules'] })
  ]);
  const ask = useMutation({
    mutationFn: () => {
      if (!canAsk) throw new Error(t('access.permissionDenied.description'));
      return api.butlerAsk(question);
    },
    onSuccess: setAnswer
  });
  const generate = useMutation({ mutationFn: () => runWrite(() => api.generateButlerReport(kind)), onSuccess: invalidate });
  const retry = useMutation({ mutationFn: (id: string) => runWrite(() => api.retryButlerReport(id)), onSuccess: invalidate });
  const saveSchedule = useMutation({
    mutationFn: (enabled: boolean) => runWrite(() => api.saveButlerSchedule(kind, frequency, enabled)), onSuccess: invalidate
  });
  if (schedules.isLoading || (canReadReports && reports.isLoading)) return <LocalizedLoadingState />;
  if (schedules.error || (canReadReports && reports.error)) return <LocalizedErrorState error={(reports.error ?? schedules.error)} />;

  const reportRows = reports.data ?? [];
  const scheduleRows = schedules.data ?? [];
  const completedReports = reportRows.filter(report => report.status === 'Completed').length;
  const retryableReports = reportRows.filter(report => report.status !== 'Completed').length;
  const enabledSchedules = scheduleRows.filter(schedule => schedule.enabled).length;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('butlerPage.butler')}
          description={t('butlerPage.askAboutTheCompanyAndManageDeterministicScheduledReports')}
          meta={<FreshnessBadge freshness="unknown" label={t('common.freshness.unknown')} />}
        />
        <Grid columns={4}>
          {canReadReports ? <>
            <MetricCard label={t('butlerPage.reports')} value={format.number(reportRows.length)} icon="journal" />
            <MetricCard label={t('common.domain.completed')} value={format.number(completedReports)} tone="success" icon="success" />
            <MetricCard label={t('common.domain.backlog')} value={format.number(retryableReports)} tone={retryableReports > 0 ? 'warning' : 'default'} icon="refresh" />
          </> : null}
          <MetricCard label={t('butlerPage.reportSchedule')} value={format.number(enabledSchedules)} tone={enabledSchedules > 0 ? 'info' : 'default'} icon="schedule" />
        </Grid>
        <Stack direction="row" spacing={3} wrap alignItems="flex-start">
          <Stack sx={{ flex: '2 1 560px', minWidth: 0 }}>
          <Card title={t('butlerPage.askTheButler')} headingLevel="h2" padding="small">
            <Stack spacing={2}>
              <FormField label={t('butlerPage.question')}>
                <TextInput value={question} onChange={setQuestion} multiline minRows={3} placeholder={t('butlerPage.question')} disabled={!canAsk || ask.isPending} />
              </FormField>
              <Stack direction="row" spacing={1.5} wrap alignItems="center">
                <Button size="small" onClick={() => {
                  if (canAsk) ask.mutate();
                }} disabled={!canAsk || !question} loading={ask.isPending}>{t('butlerPage.ask')}</Button>
                <LocalizedMutationFeedback mutation={ask} showSuccess={false} />
              </Stack>
              {answer ? (
                <Card tone="info" padding="small">
                  <Stack spacing={1.5}>
                    <StatusChip label={t('butlerPage.intent', { value0: domainLabel(answer.intent?.trim() || 'summary') })} tone="info" />
                    <Text variant="bodyStrong">{answer.answer || t('common.notAvailable')}</Text>
                    <DetailList dense columns={1} items={[
                      { label: t('common.evidence'), value: (answer.evidenceRefs ?? []).join(' · ') || t('common.notAvailable'), mono: true }
                    ]} />
                  </Stack>
                </Card>
              ) : null}
            </Stack>
          </Card>
          </Stack>
          <Stack sx={{ flex: '1 1 340px', minWidth: 0 }}>
          <Card title={t('butlerPage.reportSchedule')} headingLevel="h2" padding="small">
            <Stack spacing={2}>
              {!canWriteTenant ? <LocalizedReadOnlyNotice /> : null}
              <Grid columns={2}>
                <Select label={t('butlerPage.reportKind')} value={kind} onChange={setKind} options={['Daily', 'Weekly', 'Budget', 'Incident', 'Custom'].map(value => ({ value, label: domainLabel(value) }))} disabled={!canWriteTenant || saveSchedule.isPending} />
                <Select label={t('common.frequency')} value={frequency} onChange={setFrequency} options={['Daily', 'Weekly', 'Manual'].map(value => ({ value, label: domainLabel(value) }))} disabled={!canWriteTenant || saveSchedule.isPending} />
              </Grid>
              <Stack direction="row" wrap spacing={1}>
                <Button size="small" onClick={() => saveSchedule.mutate(true)} disabled={!canWriteTenant || saveSchedule.isPending} loading={saveSchedule.isPending}>{t('butlerPage.enable')}</Button>
                <Button tone="neutral" size="small" onClick={() => saveSchedule.mutate(false)} disabled={!canWriteTenant || saveSchedule.isPending} loading={saveSchedule.isPending}>{t('butlerPage.disable')}</Button>
                <Button tone="secondary" size="small" onClick={() => generate.mutate()} disabled={!canWriteTenant || generate.isPending} loading={generate.isPending}>{t('butlerPage.generateNow')}</Button>
              </Stack>
              <LocalizedMutationFeedback mutation={saveSchedule} successMessage={t('butlerPage.reportScheduleSaved')} />
              <LocalizedMutationFeedback mutation={generate} successMessage={t('butlerPage.reportGenerated')} />
            </Stack>
          </Card>
          </Stack>
        </Stack>
        {canReadReports ? (
          <SegmentedControl
            value={view}
            onChange={setView}
            ariaLabel={t('butlerPage.workspaceSections')}
            options={[
              { value: 'reports', label: t('butlerPage.reports') },
              { value: 'schedules', label: t('butlerPage.schedules') }
            ]}
          />
        ) : <SectionHeader title={t('butlerPage.schedules')} />}
        {view === 'reports' && canReadReports ? (
          <Card padding="small">
            <LocalizedDataTable rows={reportRows} getRowId={row => row.id ?? ''} density="compact" minWidth={980} emptyTitle={t('butlerPage.noReportsYet')} emptyDescription={t('butlerPage.generateAReportOrWaitForTheScheduler')} columns={[
              { id: 'title', header: t('butlerPage.report'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{row.title ?? t('common.notAvailable')}</Text><Text variant="caption">{domainLabel(row.kind ?? 'unknown')}</Text></Stack> },
              { id: 'summary', header: t('common.summary'), render: row => row.summary ?? t('common.notAvailable') },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status ?? 'unknown')} tone={row.status === 'Completed' ? 'success' : row.status === 'Failed' ? 'error' : 'warning'} /> },
              { id: 'evidence', header: t('common.evidence'), render: row => <Text variant="mono">{(row.evidenceRefs ?? []).join(' · ') || t('common.notAvailable')}</Text> },
              { id: 'created', header: t('common.created'), render: row => format.dateTime(row.createdAt) },
              { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => {
                if (canWriteTenant) retry.mutate(row.id ?? '');
              }} disabled={!canWriteTenant || row.status === 'Completed' || retry.isPending} loading={retry.isPending && retry.variables === row.id}>{t('common.retry')}</Button> }
            ]} />
            <LocalizedMutationFeedback mutation={retry} successMessage={t('butlerPage.reportRetried')} />
          </Card>
        ) : (
          <Card padding="small">
            <LocalizedDataTable rows={scheduleRows} getRowId={row => row.id ?? ''} density="compact" minWidth={520} emptyTitle={t('butlerPage.noSchedules')} columns={[
              { id: 'kind', header: t('butlerPage.kind'), render: row => domainLabel(row.kind ?? 'unknown') },
              { id: 'frequency', header: t('common.frequency'), render: row => domainLabel(row.frequency ?? 'unknown') },
              { id: 'enabled', header: t('common.status'), render: row => <StatusChip label={row.enabled ? t('common.enabled') : t('common.disabled')} tone={row.enabled ? 'success' : 'neutral'} /> },
              { id: 'next', header: t('butlerPage.nextRun'), render: row => row.nextRunAt ? format.dateTime(row.nextRunAt) : domainLabel('Manual') }
            ]} />
          </Card>
        )}
      </Stack>
    </ContentContainer>
  );
}
