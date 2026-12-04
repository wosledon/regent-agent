import { useTranslation } from 'react-i18next';
import { FreshnessBadge, Stack, Text } from '@regent/ui-shared';
import { useOpsFormatter } from '../../lib/formatting';
import type { OverviewFreshness as FreshnessState } from '../../lib/overviewPresentation';

export function OverviewFreshness({ state }: { state: FreshnessState }) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  const timestamp = state.timestamp;
  if (!timestamp || !Number.isFinite(Date.parse(timestamp))) return <Text variant="caption">{t('overviewPage.freshnessUnknown')}</Text>;
  return <Stack direction="row" spacing={1} wrap alignItems="center">
    <FreshnessBadge freshness={state.freshness} label={t(`overviewPage.freshnessLabel.${state.freshness}`)} />
    <Text variant="caption">
      {t(state.kind === 'loaded' ? 'overviewPage.freshnessLoaded' : 'overviewPage.freshnessSnapshot', {
        time: format.dateTime(timestamp)
      })}
    </Text>
  </Stack>;
}
