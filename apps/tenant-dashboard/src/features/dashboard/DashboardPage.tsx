import { useQuery } from '@tanstack/react-query';
import { ActivityChart, Card, CommandCanvas, ContentContainer, EmptyState, Grid, PageHeader, ProgressBar, SemanticLink, Stack, StatusChip, StatusDot, Surface, Text, designTokens } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { resolveActionCenterNextAction, resolveDashboardCardPresentation } from '../../lib/dashboardPresentation';
import { DashboardCard } from './DashboardCard';

const severityRank: Record<string, number> = { critical: 0, high: 1, medium: 2, low: 3 };

export function DashboardPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const { data, isLoading, error } = useQuery({ queryKey: ['dashboard'], queryFn: api.dashboard });
  const insights = useQuery({ queryKey: ['dashboard-insights'], queryFn: api.dashboardInsights });
  if (isLoading) return <LocalizedLoadingState label={t('dashboardPage.loadingDashboard')} />;
  if (error) return <LocalizedErrorState error={error} />;
  if (!data) return <EmptyState title={t('dashboardPage.noDashboardData')} description={t('common.notAvailable')} />;

  const metricCards = data.cards.filter(card => card.id !== 'company');
  const actions = [...(data.actions ?? [])].sort((left, right) => (severityRank[left.severity] ?? 4) - (severityRank[right.severity] ?? 4));
  const stageTotal = insights.data?.projectStages.reduce((sum, item) => sum + Number(item.count), 0) ?? 0;
  const activeProjects = insights.data?.projectStages.filter(item => !['Completed', 'Cancelled', 'Terminated'].includes(item.key)).reduce((sum, item) => sum + Number(item.count), 0) ?? 0;
  const activityTotal = insights.data?.activity.reduce((sum, point) => sum + Number(point.count), 0) ?? 0;
  const pulseItems = [
    { label: t('dashboardPage.activeProjects'), value: format.number(activeProjects) },
    { label: t('dashboardPage.openDecisions'), value: format.number(actions.filter(action => action.requiresBossDecision).length) },
    { label: t('dashboardPage.activity14Days'), value: format.number(activityTotal) }
  ];

  return (
    <ContentContainer maxWidth={designTokens.layout.wideContentMaxWidth}>
      <Stack spacing={2.5}>
        <PageHeader
          title={data.companyName}
          eyebrow={t('dashboardPage.commandCenter')}
          description={t('dashboardPage.generatedAt', { value0: format.dateTime(data.generatedAt) })}
          actions={<StatusChip tone={data.companyStatus.toLowerCase() === 'active' ? 'success' : 'neutral'} label={domainLabel(data.companyStatus)} />}
        />

        <Surface background="surface" border="top-bottom">
          <Grid spacing={0} template={{ xs: 'repeat(3, minmax(0, 1fr))', md: 'minmax(240px, 1.6fr) repeat(3, minmax(120px, 1fr))' }}>
            <Stack spacing={0.5} padding={{ xs: 2, md: 2.5 }} justifyContent="center" gridColumn={{ xs: '1 / -1', md: 'auto' }}>
              <Stack direction="row" spacing={1} alignItems="center"><StatusDot glow /><Text variant="overline" color="primary">{t('dashboardPage.companyPulse')}</Text></Stack>
              <Text variant="h2" component="h2">{domainLabel(data.companyStatus)}</Text>
              <Text variant="caption" color="text.secondary">{t('dashboardPage.operationalStatus')}</Text>
            </Stack>
            {pulseItems.map(item => <Stack key={item.label} spacing={0.75} padding={{ xs: 2, md: 2.5 }} justifyContent="center">
              <Text variant="caption" color="text.secondary">{item.label}</Text>
              <Text variant="metric" component="p">{item.value}</Text>
            </Stack>)}
          </Grid>
        </Surface>

        <Grid template={{ xs: 'minmax(0, 1fr)', lg: 'minmax(0, 1.7fr) minmax(340px, .8fr)' }}>
          <Card title={t('dashboardPage.commandMap')} headingLevel="h2" description={t('dashboardPage.commandMapHint')} padding="small" action={<StatusChip label={t('dashboardPage.liveMap')} tone={insights.error ? 'warning' : 'success'} />}>
            {insights.isLoading ? <LocalizedLoadingState /> : insights.error ? <LocalizedErrorState error={insights.error} /> : insights.data?.commandNodes.length ? (
              <CommandCanvas
                nodes={insights.data.commandNodes.map(node => ({ ...node, x: Number(node.x), y: Number(node.y) }))} links={insights.data.commandLinks}
                ariaLabel={t('dashboardPage.commandMap')} kindLabel={domainLabel} statusLabel={domainLabel}
                filterLabel={t('dashboardPage.allNodes')} fitLabel={t('common.fit')}
                zoomInLabel={t('common.zoomIn')} zoomOutLabel={t('common.zoomOut')}
                emptyLabel={t('dashboardPage.noNodes')} closeLabel={t('common.close')}
              />
            ) : <EmptyState title={t('dashboardPage.noNodes')} description={t('dashboardPage.commandMapHint')} />}
          </Card>

          <Card title={t('dashboardPage.decisionQueue')} headingLevel="h2" padding="none" fill clipped>
            <Surface paddingX={2.5} paddingY={2} border="bottom" align="between"><Text variant="metric">{format.number(actions.length)}</Text><Text variant="caption" color="text.secondary">{t('dashboardPage.openDecisions')}</Text></Surface>
            {actions.length ? <Stack spacing={0}>
              {actions.slice(0, 5).map((action, index) => (
                <Surface key={action.id} paddingX={2.5} paddingY={2} border="bottom" interactive>
                  <Stack direction="row" spacing={1.5} alignItems="flex-start">
                    <Text variant="mono" color={action.severity === 'critical' ? 'error.main' : action.severity === 'high' ? 'warning.main' : 'info.main'}>{String(index + 1).padStart(2, '0')}</Text>
                    <Stack spacing={0.75} flex="1">
                      <Text variant="bodyStrong">{action.title}</Text>
                      <Text variant="secondary">{resolveActionCenterNextAction(action, t)}</Text>
                      <Stack direction="row" spacing={1.5} wrap><Text variant="caption" color="text.secondary">{action.owner}</Text><Text variant="caption" color="text.secondary">{domainLabel(action.sourceType)}</Text></Stack>
                      <SemanticLink href={action.href}>{t('dashboardPage.openDetails')}</SemanticLink>
                    </Stack>
                  </Stack>
                </Surface>
              ))}
            </Stack> : <Surface padding={4} minHeight={280} centeredContent><Text color="text.secondary">{t('dashboardPage.noPendingActions')}</Text></Surface>}
          </Card>
        </Grid>

        {insights.data ? <Grid template={{ xs: 'minmax(0, 1fr)', lg: 'minmax(0, 1.45fr) minmax(320px, 1fr)' }}>
          <Card padding="normal" fill><ActivityChart data={insights.data.activity.map(point => ({ date: point.date, count: Number(point.count) }))} ariaLabel={t('dashboardPage.activityTitle')} formatDate={value => format.date(value)} formatCount={value => format.number(value)} /></Card>
          <Card title={t('dashboardPage.stageDistribution')} headingLevel="h2" fill>
            <Stack spacing={1.5} paddingTop={1}>
              {insights.data.projectStages.map((stage, index) => <Stack key={stage.key} spacing={0.75}>
                <Stack direction="row" justifyContent="space-between"><Stack direction="row" spacing={1} alignItems="center"><Text variant="mono" color="text.secondary">{String(index + 1).padStart(2, '0')}</Text><Text variant="secondary">{domainLabel(stage.key)}</Text></Stack><Text variant="bodyStrong">{format.number(Number(stage.count))}</Text></Stack>
                <ProgressBar label={domainLabel(stage.key)} value={Number(stage.count)} maximum={Math.max(1, stageTotal)} tone={stage.key === 'Live' || stage.key === 'Completed' ? 'success' : stage.key === 'Paused' ? 'warning' : 'primary'} />
              </Stack>)}
            </Stack>
          </Card>
        </Grid> : null}

        <Grid spacing={0} template={{ xs: 'minmax(0, 1fr)', sm: 'repeat(2, minmax(0, 1fr))', lg: 'repeat(4, minmax(0, 1fr))' }}>
          {metricCards.map(card => <DashboardCard key={card.id} card={card} presentation={resolveDashboardCardPresentation(card, { t, format, domainLabel })} />)}
        </Grid>
      </Stack>
    </ContentContainer>
  );
}
