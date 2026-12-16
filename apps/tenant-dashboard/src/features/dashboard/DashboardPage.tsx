import { useQuery } from '@tanstack/react-query';
import { Box } from '@mui/material';
import { ActivityChart, Card, CommandCanvas, ContentContainer, EmptyState, PageHeader, SemanticLink, Stack, StatusChip, Text, designTokens } from '@regent/ui-shared';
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

        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', md: 'minmax(240px, 1.6fr) repeat(3, minmax(120px, 1fr))' }, borderBlock: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
          <Stack spacing={0.5} sx={{ gridColumn: { xs: '1 / -1', md: 'auto' }, p: { xs: 2, md: 2.5 }, borderBottom: { xs: 1, md: 0 }, borderRight: { md: 1 }, borderColor: 'divider', justifyContent: 'center' }}>
            <Stack direction="row" spacing={1} alignItems="center"><Box aria-hidden="true" sx={{ width: 7, height: 7, borderRadius: '50%', bgcolor: 'primary.main', boxShadow: `0 0 16px ${designTokens.color.primary}` }} /><Text variant="overline" color="primary">{t('dashboardPage.companyPulse')}</Text></Stack>
            <Text component="h2" sx={{ fontFamily: designTokens.font.display, fontSize: { xs: '1.6rem', md: '2rem' }, lineHeight: 1.1, letterSpacing: '-.035em', fontWeight: 500 }}>{domainLabel(data.companyStatus)}</Text>
            <Text variant="caption" color="text.secondary">{t('dashboardPage.operationalStatus')}</Text>
          </Stack>
          {pulseItems.map(item => <Stack key={item.label} spacing={0.75} sx={{ p: { xs: 2, md: 2.5 }, borderRight: { md: 1 }, borderColor: 'divider', justifyContent: 'center', '&:last-child': { borderRight: 0 } }}>
            <Text variant="caption" color="text.secondary">{item.label}</Text>
            <Text component="p" sx={{ fontSize: { xs: '1.5rem', md: '1.8rem' }, fontWeight: 500, letterSpacing: '-.04em', fontVariantNumeric: 'tabular-nums' }}>{item.value}</Text>
          </Stack>)}
        </Box>

        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'minmax(0, 1.7fr) minmax(340px, .8fr)' }, gap: 2, alignItems: 'stretch' }}>
          <Card title={t('dashboardPage.commandMap')} headingLevel="h2" description={t('dashboardPage.commandMapHint')} padding="small" action={<StatusChip label={t('dashboardPage.liveMap')} tone={insights.error ? 'warning' : 'success'} />} sx={{ minWidth: 0 }}>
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

          <Card title={t('dashboardPage.decisionQueue')} headingLevel="h2" padding="none" sx={{ height: '100%', overflow: 'hidden' }}>
            <Box sx={{ px: 2.5, py: 2, borderBottom: 1, borderColor: 'divider', display: 'flex', alignItems: 'baseline', justifyContent: 'space-between' }}>
              <Text variant="metric">{format.number(actions.length)}</Text><Text variant="caption" color="text.secondary">{t('dashboardPage.openDecisions')}</Text>
            </Box>
            {actions.length ? <Stack spacing={0}>
              {actions.slice(0, 5).map((action, index) => (
                <Box key={action.id} sx={{ position: 'relative', px: 2.5, py: 2, borderBottom: 1, borderColor: 'divider', transition: 'background-color 150ms ease', '&:hover': { bgcolor: 'action.hover' }, '&:last-of-type': { borderBottom: 0 } }}>
                  <Stack direction="row" spacing={1.5} alignItems="flex-start">
                    <Text variant="mono" sx={{ color: action.severity === 'critical' ? 'error.main' : action.severity === 'high' ? 'warning.main' : 'info.main', pt: 0.25 }}>{String(index + 1).padStart(2, '0')}</Text>
                    <Stack spacing={0.75} sx={{ flex: 1, minWidth: 0 }}>
                      <Text variant="bodyStrong">{action.title}</Text>
                      <Text variant="secondary">{resolveActionCenterNextAction(action, t)}</Text>
                      <Stack direction="row" spacing={1.5} wrap><Text variant="caption" color="text.secondary">{action.owner}</Text><Text variant="caption" color="text.secondary">{domainLabel(action.sourceType)}</Text></Stack>
                      <Box sx={{ alignSelf: 'flex-start' }}><SemanticLink href={action.href}>{t('dashboardPage.openDetails')}</SemanticLink></Box>
                    </Stack>
                  </Stack>
                </Box>
              ))}
            </Stack> : <Box sx={{ p: 4, minHeight: 280, display: 'grid', placeItems: 'center', textAlign: 'center' }}><Text color="text.secondary">{t('dashboardPage.noPendingActions')}</Text></Box>}
          </Card>
        </Box>

        {insights.data ? <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'minmax(0, 1.45fr) minmax(320px, 1fr)' }, gap: 2 }}>
          <Card padding="normal"><ActivityChart data={insights.data.activity.map(point => ({ date: point.date, count: Number(point.count) }))} ariaLabel={t('dashboardPage.activityTitle')} formatDate={value => format.date(value)} formatCount={value => format.number(value)} /></Card>
          <Card title={t('dashboardPage.stageDistribution')} headingLevel="h2">
            <Stack spacing={1.5} sx={{ pt: 1 }}>
              {insights.data.projectStages.map((stage, index) => <Box key={stage.key}>
                <Stack direction="row" sx={{ justifyContent: 'space-between', mb: 0.75 }}><Stack direction="row" spacing={1} alignItems="center"><Text variant="mono" color="text.secondary">{String(index + 1).padStart(2, '0')}</Text><Text variant="secondary">{domainLabel(stage.key)}</Text></Stack><Text variant="bodyStrong">{format.number(Number(stage.count))}</Text></Stack>
                <Box role="progressbar" aria-label={domainLabel(stage.key)} aria-valuenow={Number(stage.count)} aria-valuemin={0} aria-valuemax={Math.max(1, stageTotal)} sx={{ height: 4, bgcolor: 'action.hover', overflow: 'hidden' }}>
                  <Box sx={{ width: `${stageTotal ? Number(stage.count) / stageTotal * 100 : 0}%`, height: '100%', bgcolor: stage.key === 'Live' || stage.key === 'Completed' ? 'success.main' : stage.key === 'Paused' ? 'warning.main' : 'primary.main' }} />
                </Box>
              </Box>)}
            </Stack>
          </Card>
        </Box> : null}

        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))', lg: 'repeat(4, minmax(0, 1fr))' }, borderTop: 1, borderColor: 'divider' }}>
          {metricCards.map(card => <DashboardCard key={card.id} card={card} presentation={resolveDashboardCardPresentation(card, { t, format, domainLabel })} />)}
        </Box>
      </Stack>
    </ContentContainer>
  );
}
