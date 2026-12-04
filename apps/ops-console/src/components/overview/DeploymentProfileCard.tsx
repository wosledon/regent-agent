import { useTranslation } from 'react-i18next';
import { Card, DetailList, Stack, Text } from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import type { DeploymentProfileDto } from '../../lib/api';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { overviewDeploymentValue, type OverviewFreshness as FreshnessState } from '../../lib/overviewPresentation';
import { OverviewFreshness } from './OverviewFreshness';

export function DeploymentProfileCard({ profile, loading, error, freshness, onRetry }: {
  profile: DeploymentProfileDto | undefined;
  loading: boolean;
  error: unknown;
  freshness: FreshnessState;
  onRetry: () => void;
}) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  const value = (field: unknown) => overviewDeploymentValue(field) ?? t('common.unknown');
  return <Card title={t('overviewPage.deploymentProfileTitle')} tone={error || freshness.freshness !== 'fresh' ? 'warning' : 'info'}
    sx={{ borderColor: 'divider' }}>
    {loading ? <LocalizedLoadingState /> : null}
    {error ? <LocalizedErrorState message={localizedOpsErrorMessage(error, t)} onRetry={onRetry} /> : null}
    {!loading ? <Stack spacing={1.5}>
      <DetailList dense columns={2} items={[
        { label: t('overviewPage.deploymentId'), value: value(profile?.deployment_id) },
        { label: t('overviewPage.environment'), value: value(profile?.environment) },
        { label: t('overviewPage.buildVersion'), value: value(profile?.build_version) },
        { label: t('overviewPage.operationsStorage'), value: profile?.operations_storage === 'json_files' ? t('overviewPage.operationsStorageValue') : t('common.unknown') }
      ]} />
      {profile?.read_at && Number.isFinite(Date.parse(profile.read_at)) ? <Text variant="caption">{t('overviewPage.profileReadAt', { time: format.dateTime(profile.read_at) })}</Text> : null}
      <OverviewFreshness state={freshness} />
    </Stack> : null}
  </Card>;
}
