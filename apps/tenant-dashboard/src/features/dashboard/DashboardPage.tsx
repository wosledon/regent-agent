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

const severityRank: Record<string, number> = {
  critical: 0,
  high: 1,
  medium: 2,
  low: 3
};

export function DashboardPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const { data, isLoading, error } = useQuery({ queryKey: ['dashboard'], queryFn: api.dashboard });
  const insights = useQuery({ queryKey: ['dashboard-insights'], queryFn: api.dashboardInsights });
  if (isLoading) return <LocalizedLoadingState label={t('dashboardPage.loadingDashboard')} />;
  if (error) return <LocalizedErrorState error={error} />;
  if (!data) return <EmptyState title={t('dashboardPage.noDashboardData')} description={t('common.notAvailable')} />;

  const metricCards = data.cards.filter((card) => card.id !== 'company');
  const actions = [...(data.actions ?? [])].sort((left, right) => (severityRank[left.severity] ?? 4) - (severityRank[right.severity] ?? 4));

  const stageTotal = insights.data?.projectStages.reduce((sum, item) => sum + Number(item.count), 0) ?? 0;

  return (
    <ContentContainer>
      <Stack spacing={2.5}>
        <PageHeader
          title={data.companyName}
          eyebrow={t('dashboardPage.commandCenter')}
          description={t('dashboardPage.generatedAt', { value0: format.dateTime(data.generatedAt) })}
          actions={<StatusChip tone={data.companyStatus.toLowerCase() === 'active' ? 'success' : 'neutral'} label={domainLabel(data.companyStatus)} />}
        />

        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', xl: 'minmax(0, 1.15fr) minmax(360px, 1fr)' }, gap: 2.5, alignItems: 'stretch' }}>
          <Box sx={{ position: 'relative', overflow: 'hidden', minHeight: 300, p: { xs: 2.5, sm: 3.5 }, borderRadius: 3, color: 'common.white', bgcolor: designTokens.color.navBackground, '&::after': { content: '""', position: 'absolute', width: 280, height: 280, border: `1px solid ${designTokens.color.navIndicator}`, borderRadius: '50%', right: -110, top: -130, opacity: .45 } }}>
            <Stack spacing={3} sx={{ position: 'relative', zIndex: 1, height: '100%' }}>
              <Stack direction="row" spacing={1} alignItems="center">
                <Box aria-hidden="true" sx={{ width: 7, height: 7, borderRadius: '50%', bgcolor: designTokens.color.navIndicator }} />
                <Text variant="overline" sx={{ color: designTokens.color.navIndicator }}>{t('dashboardPage.companyPulse')}</Text>
              </Stack>
              <Box>
                <Text component="p" sx={{ color: designTokens.color.navTextMuted, fontSize: '.8125rem', mb: 1 }}>{t('dashboardPage.operationalStatus')}</Text>
                <Text component="h2" sx={{ fontFamily: designTokens.font.display, fontSize: { xs: '1.75rem', sm: '2.25rem' }, lineHeight: 1.08, letterSpacing: '-.035em', fontWeight: 500, maxWidth: '18ch' }}>{domainLabel(data.companyStatus)}</Text>
              </Box>
              <Stack direction="row" spacing={3} sx={{ mt: 'auto', pt: 2, flexWrap: 'wrap' }}>
                <Box><Text variant="caption" sx={{ color: designTokens.color.navTextMuted }}>{t('dashboardPage.activeProjects')}</Text><Text component="p" sx={{ fontSize: '1.5rem', fontWeight: 600 }}>{format.number(insights.data?.projectStages.filter(item => !['Completed', 'Cancelled', 'Terminated'].includes(item.key)).reduce((sum, item) => sum + Number(item.count), 0) ?? 0)}</Text></Box>
                <Box><Text variant="caption" sx={{ color: designTokens.color.navTextMuted }}>{t('dashboardPage.openDecisions')}</Text><Text component="p" sx={{ fontSize: '1.5rem', fontWeight: 600 }}>{format.number(actions.filter(action => action.requiresBossDecision).length)}</Text></Box>
                <Box><Text variant="caption" sx={{ color: designTokens.color.navTextMuted }}>{t('dashboardPage.activity14Days')}</Text><Text component="p" sx={{ fontSize: '1.5rem', fontWeight: 600 }}>{format.number(insights.data?.activity.reduce((sum, point) => sum + Number(point.count), 0) ?? 0)}</Text></Box>
              </Stack>
            </Stack>
          </Box>

          <Card title={t('dashboardPage.decisionQueue')} headingLevel="h2" padding="none" sx={{ height: '100%' }}>
            {actions.length ? <Stack spacing={0}>
              {actions.slice(0, 4).map(action => (
                <Box key={action.id} sx={{ p: 2, borderBottom: 1, borderColor: 'divider', '&:last-of-type': { borderBottom: 0 }, transition: 'background-color 120ms ease', '&:hover': { bgcolor: 'action.hover' } }}><Stack direction="row" spacing={1.5} alignItems="flex-start">
                  <Box aria-hidden="true" sx={{ width: 7, height: 7, mt: 1, borderRadius: '50%', flexShrink: 0, bgcolor: action.severity === 'critical' ? 'error.main' : action.severity === 'high' ? 'warning.main' : 'info.main' }} />
                  <Stack spacing={0.5} sx={{ flex: 1, minWidth: 0 }}>
                    <Text variant="bodyStrong">{action.title}</Text>
                    <Text variant="secondary">{resolveActionCenterNextAction(action, t)}</Text>
                    <Stack direction="row" spacing={1.5} wrap><Text variant="caption" color="text.secondary">{action.owner}</Text><Text variant="caption" color="text.secondary">{domainLabel(action.sourceType)}</Text></Stack>
                  </Stack>
                  <SemanticLink href={action.href}>{t('dashboardPage.openDetails')}</SemanticLink>
                </Stack></Box>
              ))}
            </Stack> : <Box sx={{ p: 4, textAlign: 'center' }}><Text color="text.secondary">{t('dashboardPage.noPendingActions')}</Text></Box>}
          </Card>
        </Box>

        {insights.data?.commandNodes.length ? (
          <Card title={t('dashboardPage.commandMap')} headingLevel="h2" description={t('dashboardPage.commandMapHint')} action={<StatusChip label={t('dashboardPage.liveMap')} tone="success" />}>
            <CommandCanvas
              nodes={insights.data.commandNodes.map(node => ({ ...node, x: Number(node.x), y: Number(node.y) }))} links={insights.data.commandLinks}
              ariaLabel={t('dashboardPage.commandMap')} kindLabel={domainLabel} statusLabel={domainLabel}
              filterLabel={t('dashboardPage.allNodes')} fitLabel={t('common.fit')}
              zoomInLabel={t('common.zoomIn')} zoomOutLabel={t('common.zoomOut')}
              emptyLabel={t('dashboardPage.noNodes')}
            />
          </Card>
        ) : null}

        <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', md: 'repeat(2, minmax(0, 1fr))', xl: 'repeat(4, minmax(0, 1fr))' }, gap: 2, alignItems: 'stretch' }}>
          {metricCards.map(card => (
            <Box key={card.id} sx={{ minWidth: 0, gridColumn: card.id === 'budget' ? { md: 'span 2', xl: 'span 2' } : undefined }}>
              <DashboardCard card={card} presentation={resolveDashboardCardPresentation(card, { t, format, domainLabel })} />
            </Box>
          ))}
        </Box>

        {insights.data ? (
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', lg: 'minmax(0, 1.35fr) minmax(300px, 1fr)' }, gap: 2.5 }}>
            <Card padding="normal">
              <ActivityChart data={insights.data.activity.map(point => ({ date: point.date, count: Number(point.count) }))} ariaLabel={t('dashboardPage.activityTitle')} formatDate={value => format.date(value)} formatCount={value => format.number(value)} />
            </Card>
            <Card title={t('dashboardPage.stageDistribution')} headingLevel="h3">
              <Stack spacing={1.25}>
                {insights.data.projectStages.map(stage => (
                  <Box key={stage.key}>
                    <Stack direction="row" sx={{ justifyContent: 'space-between', mb: 0.5 }}><Text variant="secondary">{domainLabel(stage.key)}</Text><Text variant="caption">{format.number(Number(stage.count))}</Text></Stack>
                    <Box role="progressbar" aria-label={domainLabel(stage.key)} aria-valuenow={Number(stage.count)} aria-valuemin={0} aria-valuemax={Math.max(1, stageTotal)} sx={{ height: 5, borderRadius: 3, bgcolor: 'border.subtle', overflow: 'hidden' }}>
                      <Box sx={{ width: `${stageTotal ? Number(stage.count) / stageTotal * 100 : 0}%`, height: '100%', bgcolor: stage.key === 'Live' || stage.key === 'Completed' ? 'success.main' : stage.key === 'Paused' ? 'warning.main' : 'primary.main' }} />
                    </Box>
                  </Box>
                ))}
              </Stack>
            </Card>
          </Box>
        ) : null}
      </Stack>
    </ContentContainer>
  );
}
