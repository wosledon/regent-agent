import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Card, Grid, PageHeader, Stack, Text } from '@regent/ui-shared';
import { DeploymentProfileCard } from '../components/overview/DeploymentProfileCard';
import { OperationsTopology } from '../components/overview/OperationsTopology';
import { OverviewCard } from '../components/overview/OverviewCard';
import { api } from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { useOpsFormatter } from '../lib/formatting';
import { localizedCount } from '../lib/localizedCount';
import {
  backupCoverageTruth, backupEvidenceScopeResource, hasCompleteOverviewCounts, offsiteStatusResource,
  overviewCount, overviewPendingApprovalsTone, overviewResponseFreshness,
  resolveBackupProfileSelection, summarizeOverviewAlerts, summarizeOverviewComponents
} from '../lib/overviewPresentation';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { platformStatusTone, statusFreshness } from '../lib/statusPresentation';

export function OverviewPage({ operatorId }: { operatorId: string }) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const status = useQuery({ queryKey: opsQueryKeys.operationalStatus(operatorId), queryFn: api.operationalStatus, refetchInterval: opsPollingIntervals.status });
  const alerts = useQuery({
    queryKey: opsQueryKeys.alerts(operatorId),
    queryFn: () => api.alerts({ limit: 100, sort: 'updatedAt', direction: 'desc' }),
    refetchInterval: opsPollingIntervals.alerts
  });
  const grants = useQuery({ queryKey: opsQueryKeys.grants(operatorId), queryFn: () => api.grants({ limit: 100 }), refetchInterval: opsPollingIntervals.grants });
  const tenants = useQuery({ queryKey: opsQueryKeys.tenants(operatorId), queryFn: () => api.tenants({ limit: 100 }), refetchInterval: opsPollingIntervals.tenants });
  const backups = useQuery({ queryKey: opsQueryKeys.backups(operatorId), queryFn: api.backups, refetchInterval: opsPollingIntervals.backups });
  const deploymentIdentityPending = status.isLoading && !status.data;
  const backupSelection = resolveBackupProfileSelection({
    profiles: deploymentIdentityPending ? undefined : backups.data,
    deploymentId: status.data?.deployment_profile?.deployment_id
  });
  const backupProfile = backupSelection.kind === 'selected' ? backupSelection.profile : undefined;
  const coverage = useQuery({
    queryKey: opsQueryKeys.backupCoverage(operatorId, backupProfile?.id ?? ''),
    queryFn: () => api.backupCoverage(backupProfile?.id ?? ''),
    enabled: Boolean(backupProfile),
    refetchInterval: opsPollingIntervals.backups
  });

  const statusData = status.data;
  const health = statusData ? statusFreshness(statusData) : null;
  const healthFreshness = overviewResponseFreshness(health?.snapshotAt, status.dataUpdatedAt, Boolean(statusData), status.error);
  const healthStale = healthFreshness.freshness !== 'fresh';
  const healthTone = statusData ? platformStatusTone(statusData.overall_status, { stale: healthStale, snapshotAt: health?.snapshotAt }) : 'default';
  const alertsSummary = summarizeOverviewAlerts(alerts.data);
  const alertsFreshness = overviewResponseFreshness(alerts.data?.snapshot_at, alerts.dataUpdatedAt, Boolean(alerts.data), alerts.error);
  const grantsFreshness = overviewResponseFreshness(grants.data?.snapshot_at, grants.dataUpdatedAt, Boolean(grants.data), grants.error);
  const tenantsFreshness = overviewResponseFreshness(tenants.data?.snapshot_at, tenants.dataUpdatedAt, Boolean(tenants.data), tenants.error);
  const backupError = backups.error ?? coverage.error;
  const coverageFreshness = overviewResponseFreshness(coverage.data?.snapshotAt, coverage.dataUpdatedAt, Boolean(coverage.data), backupError);
  const profilesFreshness = overviewResponseFreshness(null, backups.dataUpdatedAt, Boolean(backups.data), backups.error);
  const deploymentFreshness = overviewResponseFreshness(statusData?.deployment_profile?.read_at, status.dataUpdatedAt, Boolean(statusData), status.error);
  const grantSummary = grants.data?.summary;
  const tenantSummary = tenants.data?.summary;
  const grantsSummaryComplete = hasCompleteOverviewCounts(grantSummary?.pending, grantSummary?.active, grantSummary?.expired, grantSummary?.revoked, grantSummary?.total);
  const tenantsSummaryComplete = hasCompleteOverviewCounts(tenantSummary?.active, tenantSummary?.suspended, tenantSummary?.totalEmployees, tenantSummary?.totalRunners);
  const pendingCount = grantsSummaryComplete ? overviewCount(grantSummary?.pending) : null;
  const activeGrants = overviewCount(grantSummary?.active);
  const tenantCount = tenantsSummaryComplete ? overviewCount(tenants.data?.matched_total) : null;
  const componentHealth = summarizeOverviewComponents(statusData?.components ?? []);
  const backupLoading = backups.isLoading || deploymentIdentityPending || Boolean(backupProfile && coverage.isLoading);
  const backupTruth = backupCoverageTruth(coverage.data, { error: backupError });
  const backupOverallStatus = backupTruth.status;
  const backupTone = backupTruth.tone;
  const backupValue = backups.error ? t('common.unknown') : backupSelection.kind === 'not_configured' ? domainLabel('NotConfigured')
    : backupSelection.kind === 'selection_required' ? t('backupsPage.selectionRequiredTitle')
      : backupSelection.kind === 'invalid_profile_id' ? t('backupsPage.invalidProfileTitle')
        : backupSelection.kind === 'deployment_mismatch' ? t('backupsPage.deploymentMismatchTitle')
          : coverage.data ? domainLabel(backupOverallStatus) : t('common.unknown');
  const backupHint = backups.error ? t('overviewPage.summaryUnavailable') : backupSelection.kind === 'selection_required' ? t('backupsPage.selectionRequiredDescription')
    : backupSelection.kind === 'not_configured' ? t('backupsPage.noProfileTitle')
      : backupSelection.kind === 'invalid_profile_id' ? t('backupsPage.invalidProfileDescription')
        : backupSelection.kind === 'deployment_mismatch' ? t('backupsPage.deploymentMismatchDescription', {
          profile: backupSelection.profile.id, profileDeployment: backupSelection.profile.deploymentId, deployment: backupSelection.deploymentId
        })
          : coverage.data ? <Stack spacing={0.5}>
            <Text variant="caption">{t('overviewPage.backupProfileContext', { id: backupSelection.profile.id })}</Text>
            <Text variant="caption">{t('backupsPage.effectiveRpo', { duration: coverage.data.effectiveRpoMinutes == null ? domainLabel('Unverified') : format.duration(coverage.data.effectiveRpoMinutes, 'minute') })}</Text>
            <Text variant="caption">{t('backupsPage.effectiveRto', { duration: coverage.data.effectiveRtoMinutes == null ? t('backupsPage.notMeasured') : format.duration(coverage.data.effectiveRtoMinutes, 'minute') })}</Text>
            <Text variant="caption">{t('backupsPage.offsiteValue', { status: t(offsiteStatusResource(coverage.data.offsiteStatus)) })}</Text>
            <Text variant="caption">{t('backupsPage.evidenceScopeValue', { scope: t(backupEvidenceScopeResource(coverage.data.evidenceScope)) })}</Text>
          </Stack> : t('overviewPage.summaryUnavailable');
  const backupTo = backupProfile ? `/backups?profileId=${encodeURIComponent(backupProfile.id)}` : '/backups';

  return <Stack spacing={2.5}>
    <PageHeader title={t('overviewPage.title')} description={t('overviewPage.description')} />
    <DeploymentProfileCard profile={statusData?.deployment_profile} loading={status.isLoading}
      error={status.error} freshness={deploymentFreshness} onRetry={() => void status.refetch()} />
    {statusData ? <Card title={t('overviewPage.topologyTitle')} description={t('overviewPage.topologyDescription')} padding="small">
      <OperationsTopology components={statusData.components} overallStatus={statusData.overall_status}
        overallLabel={healthStale ? t('statusPage.staleUnknown') : domainLabel(statusData.overall_status)}
        ariaLabel={t('overviewPage.topologyTitle')} statusLabel={domainLabel}
        formatLatency={latency => latency === null ? t('common.unknown') : `${format.number(latency)} ms`}
        formatCheckedAt={checkedAt => checkedAt ? format.dateTime(checkedAt) : t('common.unknown')}
        selectComponentLabel={t('overviewPage.selectComponent')} />
    </Card> : null}
    <Grid columns={3} spacing={1.5}>
      <OverviewCard testId="overview-platform" title={t('statusPage.overallStatus')} icon="platform"
        tone={healthTone === 'neutral' ? 'default' : healthTone}
        to="/platform#incidents" linkLabel={t('shellLogin.links.platform')} loading={status.isLoading}
        error={status.error} freshness={healthFreshness} onRetry={() => void status.refetch()}
        value={statusData ? healthStale ? t('statusPage.staleUnknown') : domainLabel(statusData.overall_status) : t('common.unknown')}
        hint={<Stack direction="row" spacing={1} wrap alignItems="center">
          <Text variant="caption">{statusData ? localizedCount(t, format, 'statusPage.componentCount', statusData.components.length) : t('common.unknown')}</Text>
          {componentHealth.unhealthy ? <Text variant="caption" color="error">{t('overviewPage.unhealthyComponents', { count: format.number(componentHealth.unhealthy) })}</Text> : null}
          {componentHealth.unknown ? <Text variant="caption" color="text.secondary">{t('overviewPage.unknownComponents', { count: format.number(componentHealth.unknown) })}</Text> : null}
        </Stack>} />
      <OverviewCard testId="overview-alerts" title={t('observabilityPage.alertsTitle')} icon="observability"
        tone={!alertsSummary.complete && !alertsSummary.activeCount ? 'default' : alertsSummary.highest?.level === 'L3' || alertsSummary.highest?.level === 'L4' ? 'error' : alertsSummary.activeCount ? 'warning' : 'success'}
        to="/observability#alerts" linkLabel={t('shellLogin.links.observability')} loading={alerts.isLoading}
        error={alerts.error} freshness={alertsFreshness} onRetry={() => void alerts.refetch()}
        value={!alerts.data ? t('common.unknown') : localizedCount(t, format,
          alertsSummary.complete ? 'observabilityPage.alertCount' : 'observabilityPage.loadedAlertCount', alertsSummary.activeCount)}
        hint={!alerts.data ? t('common.unknown') : alertsSummary.highest
          ? `${t('observabilityPage.level')} · ${domainLabel(alertsSummary.highest.level)} · ${alertsSummary.highest.sloName}`
          : alertsSummary.complete ? t('observabilityPage.noActiveAlertsTitle') : t('overviewPage.noActiveAlertsLoaded')} />
      <OverviewCard testId="overview-approvals" title={t('overviewPage.pendingApprovalsTitle')} icon="approvals"
        tone={overviewPendingApprovalsTone(pendingCount)} to="/support-grants" linkLabel={t('shellLogin.links.support')}
        loading={grants.isLoading} error={grants.error} freshness={grantsFreshness} onRetry={() => void grants.refetch()}
        value={pendingCount === null ? t('overviewPage.summaryUnavailable') : localizedCount(t, format, 'overviewPage.pendingApprovals', pendingCount)}
        hint={grantsSummaryComplete ? <Stack spacing={0.5}>
          <Text variant="caption">{localizedCount(t, format, 'overviewPage.activeGrants', activeGrants ?? 0)}</Text>
          <Text variant="caption">{t('overviewPage.grantBreakdown', {
            expired: format.number(overviewCount(grantSummary?.expired) ?? 0), revoked: format.number(overviewCount(grantSummary?.revoked) ?? 0),
            total: format.number(overviewCount(grantSummary?.total) ?? 0)
          })}</Text>
        </Stack> : t('overviewPage.summaryUnavailable')} />
      <OverviewCard testId="overview-backups" title={t('backupsPage.coverageTitle')} icon="backups"
        tone={backupTone} to={backupTo} linkLabel={t('shellLogin.links.backups')}
        loading={backupLoading} error={backupError} freshness={backupSelection.kind === 'selected' ? coverageFreshness : profilesFreshness} onRetry={() => {
          if (backups.error) void backups.refetch();
          if (coverage.error) void coverage.refetch();
        }} value={backupValue} hint={backupHint} />
      <OverviewCard testId="overview-tenants" title={t('overviewPage.tenantsTitle')} icon="tenants" tone="default"
        to="/tenants" linkLabel={t('shellLogin.links.tenants')} loading={tenants.isLoading} error={tenants.error}
        freshness={tenantsFreshness} onRetry={() => void tenants.refetch()}
        value={tenantCount === null ? t('overviewPage.summaryUnavailable') : localizedCount(t, format, 'overviewPage.tenants', tenantCount)}
        hint={tenantsSummaryComplete ? <Stack spacing={0.5}>
          <Text variant="caption">{t('overviewPage.tenantResources', {
            employees: format.number(overviewCount(tenantSummary?.totalEmployees) ?? 0), runners: format.number(overviewCount(tenantSummary?.totalRunners) ?? 0)
          })}</Text>
          <Text variant="caption">{t('overviewPage.tenantStatuses', {
            active: format.number(overviewCount(tenantSummary?.active) ?? 0), suspended: format.number(overviewCount(tenantSummary?.suspended) ?? 0)
          })}</Text>
        </Stack> : t('overviewPage.summaryUnavailable')} />
    </Grid>
    <Stack direction="row" spacing={1} wrap>
      <Text variant="caption">{t('overviewPage.deferredScope')}</Text>
    </Stack>
  </Stack>;
}
