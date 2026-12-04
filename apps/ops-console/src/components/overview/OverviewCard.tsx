import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, Icon, Stack, Text, type CardTone, type IconName } from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import { OperationsLink } from '../OperationsLink';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { overviewCardTone, type OverviewFreshness as FreshnessState } from '../../lib/overviewPresentation';
import { OverviewFreshness } from './OverviewFreshness';

export interface OverviewCardProps {
  title: string;
  icon: IconName;
  tone?: CardTone;
  to: string;
  linkLabel: string;
  loading: boolean;
  error: unknown;
  freshness: FreshnessState;
  onRetry: () => void;
  value: ReactNode;
  hint?: ReactNode;
  testId: string;
}

export function OverviewCard({ title, icon, tone = 'default', to, linkLabel, loading, error, freshness, onRetry, value, hint, testId }: OverviewCardProps) {
  const { t } = useTranslation();
  const failed = Boolean(error);
  const resolvedTone = overviewCardTone(tone, { loading, error, freshness });
  return (
    <div data-testid={testId}>
    <Card
      title={title}
      padding="small"
      tone={resolvedTone}
      footer={<OperationsLink to={to} sx={{ minHeight: 44, width: '100%', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>{linkLabel} <Icon name="chevronRight" sx={{ fontSize: 14 }} /></OperationsLink>}
      sx={{ height: '100%' }}
    >
      <Stack spacing={1.25}>
        <Stack direction="row" spacing={1} alignItems="center">
          <Icon name={icon} sx={{ color: resolvedTone === 'default' ? 'text.secondary' : `${resolvedTone}.main` }} />
          {loading ? <LocalizedLoadingState inline /> : <Text variant="metric">{value}</Text>}
        </Stack>
        {failed ? <LocalizedErrorState inline stale={Boolean(freshness.timestamp)}
          message={localizedOpsErrorMessage(error, t)} onRetry={onRetry} /> : null}
        {!loading && (!failed || freshness.timestamp) && hint ? <Text component="div" variant="secondary">{hint}</Text> : null}
        {!loading ? <OverviewFreshness state={freshness} /> : null}
      </Stack>
    </Card>
    </div>
  );
}
