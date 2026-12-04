import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Card, Grid, MetricCard, Stack, StatusChip, Text, type CardTone, type ChipTone } from '@regent/ui-shared';
import type { BackupCoverage, RestoreJobPage } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { localizedCount } from '../../lib/localizedCount';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import {
  backupCoverageTruth, backupEvidenceScopeResource, backupSnapshotAge, offsiteStatusResource, restoreMeasurementStatusResource
} from '../../lib/overviewPresentation';

export interface BackupCoveragePanelProps {
  coverage: UseQueryResult<BackupCoverage>;
  restores: UseQueryResult<RestoreJobPage>;
}

function cardTone(tone: ChipTone): CardTone {
  return tone === 'neutral' ? 'default' : tone;
}

export function BackupCoveragePanel({ coverage, restores }: BackupCoveragePanelProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const data = coverage.data;
  const duration = (value: number | null | undefined) => value == null ? t('common.unavailable') : format.duration(value, 'minute');
  const timestamp = (value: string | null | undefined) => {
    if (!value) return t('common.never');
    if (!Number.isFinite(Date.parse(value))) return t('common.notProvided');
    return format.dateTime(value);
  };
  const truth = backupCoverageTruth(data, { error: coverage.error });
  const snapshotAge = backupSnapshotAge(data?.snapshotAt);
  const freshness = truth.freshness;
  const freshnessLabel = freshness === 'fresh' ? t('backupsPage.freshnessFresh')
    : freshness === 'stale' ? t('backupsPage.freshnessStale') : t('backupsPage.freshnessUnknown');
  const measurementStatus = truth.measurementStatus;
  const rtoDuration = data?.effectiveRtoMinutes == null ? t('backupsPage.notMeasured') : duration(data.effectiveRtoMinutes);
  const componentRtoEvidence = data?.componentRtoMinutes
    ? Object.entries(data.componentRtoMinutes).map(([component, minutes]) => t('backupsPage.componentDrill', {
      component: domainLabel(component), duration: minutes == null ? t('backupsPage.notMeasured') : format.duration(minutes, 'minute')
    }))
    : [];
  const pendingApprovals: number | null = restores.data && !restores.isPlaceholderData && !restores.error
    ? restores.data.items.filter(job => job.status === 'PendingApproval').length
    : null;
  const pendingApprovalsTone: CardTone = pendingApprovals === null ? 'default' : pendingApprovals > 0 ? 'warning' : 'success';
  const pendingApprovalsValue = pendingApprovals === null
    ? restores.isLoading ? t('common.loading') : restores.data || restores.isPlaceholderData ? t('common.domain.stale') : t('common.unknown')
    : format.number(pendingApprovals);
  const pendingApprovalsMetric = <MetricCard label={t('backupsPage.pendingApprovals')} icon="approval" tone={pendingApprovalsTone}
    value={<span data-testid="pending-approvals-value" data-tone={pendingApprovalsTone}>{pendingApprovalsValue}</span>} hint={t('backupsPage.pendingOnPage')} />;

  if (coverage.isLoading) return <Card title={t('backupsPage.coverageTitle')}><Stack spacing={2}>{pendingApprovalsMetric}<LocalizedLoadingState inline /></Stack></Card>;
  if (coverage.error && !data) return <Card title={t('backupsPage.coverageTitle')}><Stack spacing={2}>{pendingApprovalsMetric}<LocalizedErrorState message={localizedOpsErrorMessage(coverage.error, t)} onRetry={() => void coverage.refetch()} /></Stack></Card>;
  if (!data) return <Card title={t('backupsPage.coverageTitle')}>{pendingApprovalsMetric}</Card>;

  const overallStatus = truth.status;
  const overallTone = truth.tone === 'default' ? 'neutral' : truth.tone;
  const offsiteStatus = data.offsiteStatus;
  return <Stack spacing={2}>
    {coverage.error ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(coverage.error, t)} onRetry={() => void coverage.refetch()} /> : null}
    <Grid columns={4}>
      <MetricCard label={t('backupsPage.coverageTitle')} icon="backup" tone={cardTone(overallTone)}
        value={<StatusChip data-testid="coverage-overall-status" data-tone={overallTone} label={domainLabel(overallStatus)} tone={overallTone} />} />
      <MetricCard label={t('backupsPage.rpo')} icon="clock" tone={cardTone(truth.rpoTone)}
        value={<Stack spacing={0.5}><Text variant="metric">{duration(data.effectiveRpoMinutes)}</Text><StatusChip data-testid="coverage-rpo-status" data-tone={truth.rpoTone} label={domainLabel(data.rpoStatus)} tone={truth.rpoTone} /></Stack>}
        hint={t('backupsPage.targetDuration', { duration: duration(data.targetRpoMinutes) })} />
      <MetricCard label={t('backupsPage.rto')} icon="activity" tone={cardTone(truth.rtoTone)}
        value={<Stack spacing={0.5}><Text variant="metric">{rtoDuration}</Text><StatusChip data-testid="coverage-rto-status" data-tone={truth.rtoTone} label={domainLabel(data.rtoStatus)} tone={truth.rtoTone} /></Stack>}
        hint={t('backupsPage.targetDuration', { duration: duration(data.targetRtoMinutes) })} />
      {pendingApprovalsMetric}
    </Grid>
    <Card title={t('backupsPage.coverageEvidence')}>
      <Stack spacing={1}>
        <Text>{t('backupsPage.coverageStatus', { status: domainLabel(overallStatus) })}</Text>
        <Text>{localizedCount(t, format, 'backupsPage.componentCount', data.enabledComponents.length)}</Text>
        <Text>{t('backupsPage.coverageComponents', { components: data.enabledComponents.length ? format.list(data.enabledComponents.map(component => domainLabel(component))) : t('common.none') })}</Text>
        <Text>{t('backupsPage.sharedRecoveryPoint', { time: timestamp(data.lastSuccessfulSnapshotAt) })}</Text>
        <Text>{t('backupsPage.effectiveRpo', { duration: duration(data.effectiveRpoMinutes) })}</Text>
        <Text>{t('backupsPage.targetRpo', { duration: duration(data.targetRpoMinutes) })}</Text>
        <Text>{t('backupsPage.effectiveRto', { duration: rtoDuration })}</Text>
        <Text>{t('backupsPage.targetRto', { duration: duration(data.targetRtoMinutes) })}</Text>
        <Text>{t('backupsPage.lastVerifiedFullRestore', { time: timestamp(data.lastVerifiedFullRestoreAt) })}</Text>
        <Text>{t('backupsPage.evidenceScopeValue', { scope: t(backupEvidenceScopeResource(data.evidenceScope)) })}</Text>
        <StatusChip data-testid="coverage-offsite-status" data-tone={truth.offsiteTone} label={t('backupsPage.offsiteStatusValue', { status: t(offsiteStatusResource(offsiteStatus)) })} tone={truth.offsiteTone} />
        <Text>{t('backupsPage.lastOffsiteVerified', { time: timestamp(data.lastOffsiteVerifiedAt) })}</Text>
        <StatusChip data-testid="coverage-freshness-status" data-tone={truth.freshnessTone} label={t('backupsPage.freshnessStatus', { status: freshnessLabel })} tone={truth.freshnessTone} />
        <Text>{t('backupsPage.snapshotFreshness', { time: timestamp(data.snapshotAt), age: snapshotAge == null ? t('common.unknown') : format.duration(snapshotAge, 'minute') })}</Text>
        <StatusChip data-testid="coverage-measurement-status" data-tone={truth.measurementTone} label={t('backupsPage.measurementStatusValue', { status: t(restoreMeasurementStatusResource(measurementStatus)) })} tone={truth.measurementTone} />
        <Text variant="caption">{t('backupsPage.manifestVerificationExplanation')}</Text>
        <Text>{t('backupsPage.componentDrills', { drills: componentRtoEvidence.length ? format.list(componentRtoEvidence) : t('common.none') })}</Text>
      </Stack>
    </Card>
  </Stack>;
}
