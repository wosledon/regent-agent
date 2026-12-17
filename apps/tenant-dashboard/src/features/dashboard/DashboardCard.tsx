import { DonutChart, ProgressBar, SemanticLink, Stack, StatusChip, Surface, Text, type ChipTone, designTokens } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import type { components } from '../../lib/api-client/schema';
import { LocalizedFreshnessBadge } from '../common/LocalizedFreshnessBadge';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { resolveDashboardCardPresentation, type ResolvedDashboardCard } from '../../lib/dashboardPresentation';

type DashboardCardData = components['schemas']['DashboardCard'];
interface DashboardCardProps {
  card: DashboardCardData;
  presentation?: ResolvedDashboardCard;
}

const severityTone: Record<string, ChipTone> = { low: 'neutral', medium: 'info', high: 'warning', critical: 'error' };

export function DashboardCard({ card, presentation: resolved }: DashboardCardProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const presentation = resolved ?? resolveDashboardCardPresentation(card, { t, format, domainLabel });
  const metric = presentation.metric || presentation.summary || t('common.notAvailable');
  const summary = presentation.summary || t('common.notAvailable');
  const budgetMetric = card.id === 'budget' ? card.metricPresentation : undefined;
  const usedPercent = budgetMetric?.kind === 'percent' && typeof budgetMetric.value === 'number' && Number.isFinite(budgetMetric.value)
    ? Math.max(0, Math.min(1, budgetMetric.value)) : null;
  const ratioValues = card.summaryValues;
  const numerator = card.id === 'organization' ? Number(ratioValues?.activeCount) : card.id === 'projects' ? Number(ratioValues?.secondaryCount) : null;
  const denominator = card.id === 'organization' ? Number(ratioValues?.totalCount) : card.id === 'projects' ? Number(ratioValues?.count) : null;
  const ratio = numerator !== null && denominator !== null && Number.isFinite(numerator) && Number.isFinite(denominator) && denominator > 0
    ? Math.max(0, Math.min(1, numerator / denominator)) : null;
  const ratioLabel = card.id === 'organization' ? t('dashboardPage.capacityUsed') : t('dashboardPage.projectsAtRisk');

  return (
    <Surface component="section" padding={{ xs: 2, md: 2.5 }} border="bottom" interactive>
      <Stack spacing={1.5}>
        <Stack direction="row" spacing={1} alignItems="center" justifyContent="space-between">
          <Text variant="cardTitle" component="h2">{presentation.title}</Text><LocalizedFreshnessBadge freshness={card.freshness} />
        </Stack>
        <Stack direction="row" spacing={1.5} alignItems="center" justifyContent="space-between">
          <Text variant="metric" component="span" wrapAnywhere>{metric}</Text><StatusChip tone={severityTone[card.severity] ?? 'neutral'} label={domainLabel(card.severity)} />
        </Stack>
        {summary !== metric ? <Text variant="secondary">{summary}</Text> : null}
        {usedPercent !== null ? <DonutChart ariaLabel={presentation.title} centerLabel={t('common.domain.used')} centerValue={t('dashboardPage.budgetUsed', { value: format.percent(usedPercent) })}
          segments={[{ id: 'used', label: t('common.domain.used'), value: usedPercent, displayValue: format.percent(usedPercent), color: designTokens.color.primary }, ...(usedPercent < 1 ? [{ id: 'available', label: t('common.domain.available'), value: 1 - usedPercent, displayValue: format.percent(1 - usedPercent), color: designTokens.color.borderDefault }] : [])]} size={112} /> : null}
        {ratio !== null ? <Stack spacing={0.75}>
          <Stack direction="row" justifyContent="space-between"><Text variant="caption" color="text.secondary">{ratioLabel}</Text><Text variant="caption">{format.percent(ratio)}</Text></Stack>
          <ProgressBar label={ratioLabel} value={Math.round(ratio * 100)} tone={card.id === 'projects' && ratio > 0 ? 'warning' : 'primary'} />
        </Stack> : null}
        <SemanticLink href={card.href}>{t('dashboardPage.openDetails')}</SemanticLink>
      </Stack>
    </Surface>
  );
}
