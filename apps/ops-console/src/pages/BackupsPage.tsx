import { useCallback, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';
import { ConfirmDialog, EmptyState, FormField, Grid, PageHeader, SegmentedControl, Select, Stack, StatusChip, Text } from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { BackupCoveragePanel } from '../components/backups/BackupCoveragePanel';
import { BackupJobsPanel } from '../components/backups/BackupJobsPanel';
import { BackupProfileForm } from '../components/backups/BackupProfileForm';
import { RestoreApprovalDialog, type RestoreApprovalInput } from '../components/backups/RestoreApprovalDialog';
import { RestoreJobsPanel } from '../components/backups/RestoreJobsPanel';
import { RestoreRequestCard, type RestoreRequestInput } from '../components/backups/RestoreRequestCard';
import { BACKUP_PAGE_SIZE, enabledProfileComponents, isOriginalApprover, isSelfApproval } from '../components/backups/backupPresentation';
import { fetchRestoreBackupEvidence } from '../components/backups/restoreEvidence';
import { useCursorPage } from '../components/backups/useCursorPage';
import { useInvalidCursorRecovery } from '../components/backups/useInvalidCursorRecovery';
import { api, createWriteIntent, type BackupProfile, type RestoreJob, type WriteIntent } from '../lib/api';
import { useDomainLabels } from '../lib/domainLabels';
import { localizedOpsErrorMessage } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { overviewDeploymentValue, resolveBackupProfileSelection } from '../lib/overviewPresentation';
import { opsPollingIntervals, opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';

interface RunConfirmation {
  profileId: string;
  intent: WriteIntent;
}

interface ApprovalConfirmation {
  job: RestoreJob;
}

function backupJobsQueryOptions(operatorId: string, profileId: string, cursor?: string) {
  return {
    queryKey: opsQueryKeys.backupJobs(operatorId, profileId, cursor),
    queryFn: () => api.backupJobs({ profile_id: profileId, limit: BACKUP_PAGE_SIZE, cursor }),
    retry: false
  };
}

function restoreJobsQueryOptions(operatorId: string, profileId: string, cursor?: string) {
  return {
    queryKey: opsQueryKeys.restoreJobs(operatorId, profileId, cursor),
    queryFn: () => api.restoreJobs({ profile_id: profileId, limit: BACKUP_PAGE_SIZE, cursor }),
    retry: false
  };
}

export function BackupsPage({ operatorId, canWrite = false }: { operatorId: string; canWrite?: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const profilesKey = opsQueryKeys.backups(operatorId);
  const profiles = useQuery({ queryKey: profilesKey, queryFn: api.backups, refetchInterval: opsPollingIntervals.backups });
  const deployment = useQuery({
    queryKey: opsQueryKeys.operationalStatus(operatorId),
    queryFn: api.operationalStatus,
    enabled: Boolean(operatorId),
    refetchInterval: opsPollingIntervals.status
  });

  if (profiles.isLoading) return <LocalizedLoadingState />;
  if (profiles.error && !profiles.data) return <LocalizedErrorState message={localizedOpsErrorMessage(profiles.error, t)} onRetry={() => void profiles.refetch()} />;
  if (deployment.isLoading && !deployment.data) return <LocalizedLoadingState />;

  const deploymentId = overviewDeploymentValue(deployment.data?.deployment_profile?.deployment_id);
  const requestedProfileIds = searchParams.getAll('profileId');
  const requestedProfileId = requestedProfileIds.length === 0 ? undefined : requestedProfileIds.length === 1 ? requestedProfileIds[0] : '';
  const selection = resolveBackupProfileSelection({ profiles: profiles.data, requestedProfileId, deploymentId });
  if (selection.kind === 'not_configured' && !profiles.error) return <EmptyState title={t('backupsPage.noProfileTitle')} description={t('backupsPage.noProfileDescription')} />;
  const profile = selection.kind === 'selected' || selection.kind === 'deployment_mismatch' ? selection.profile : undefined;
  const selectProfile = (profileId: string) => {
    if (!profileId) return;
    const next = new URLSearchParams(searchParams);
    next.set('profileId', profileId);
    setSearchParams(next);
  };

  return <Stack spacing={2.5}>
    <PageHeader title={t('backupsPage.title')} description={t('backupsPage.description')}
      meta={!canWrite ? <Text variant="caption">{t('backupsPage.readOnly')}</Text> : undefined}
      actions={<FormField label={t('backupsPage.profileSelectorLabel')}><Select label={t('backupsPage.profileSelectorLabel')} value={profile?.id ?? ''}
        onChange={selectProfile} options={[
          ...(profile ? [] : [{ value: '', label: t('backupsPage.selectionRequiredTitle') }]),
          ...(profiles.data ?? []).map(item => ({ value: item.id, label: t('backupsPage.profileOption', { id: item.id, deployment: item.deploymentId }) }))
        ]} /></FormField>} />
    {profiles.error ? <LocalizedErrorState inline stale message={localizedOpsErrorMessage(profiles.error, t)} onRetry={() => void profiles.refetch()} /> : null}
    {!deploymentId || deployment.error ? <StatusChip tone="warning" label={t('backupsPage.deploymentUnverified')} /> : null}
    {selection.kind === 'selection_required' ? <EmptyState title={t('backupsPage.selectionRequiredTitle')} description={t('backupsPage.selectionRequiredDescription')} /> : null}
    {selection.kind === 'invalid_profile_id' ? <EmptyState title={t('backupsPage.invalidProfileTitle')} description={t('backupsPage.invalidProfileDescription')} /> : null}
    {selection.kind === 'deployment_mismatch' ? <EmptyState title={t('backupsPage.deploymentMismatchTitle')} description={t('backupsPage.deploymentMismatchDescription', {
      profile: selection.profile.id, profileDeployment: selection.profile.deploymentId, deployment: selection.deploymentId
    })} /> : null}
    {selection.kind === 'selected' ? <BackupsWorkspace key={selection.profile.id} operatorId={operatorId} profile={selection.profile} canWrite={canWrite} queryClient={queryClient} /> : null}
  </Stack>;
}

interface BackupsWorkspaceProps {
  operatorId: string;
  profile: BackupProfile;
  canWrite: boolean;
  queryClient: ReturnType<typeof useQueryClient>;
}

function BackupsWorkspace({ operatorId, profile, canWrite, queryClient }: BackupsWorkspaceProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const jobsPagination = useCursorPage();
  const restoresPagination = useCursorPage();
  const { reset: resetJobsPagination } = jobsPagination;
  const { reset: resetRestoresPagination } = restoresPagination;
  const coverage = useQuery({
    queryKey: opsQueryKeys.backupCoverage(operatorId, profile.id),
    queryFn: () => api.backupCoverage(profile.id),
    refetchInterval: opsPollingIntervals.backups
  });
  const jobs = useQuery({
    ...backupJobsQueryOptions(operatorId, profile.id, jobsPagination.cursor),
    refetchInterval: opsPollingIntervals.backups,
    placeholderData: (previous, previousQuery) => previousQuery?.queryKey[3] === profile.id ? previous : undefined
  });
  const restores = useQuery({
    ...restoreJobsQueryOptions(operatorId, profile.id, restoresPagination.cursor),
    refetchInterval: opsPollingIntervals.backups,
    placeholderData: (previous, previousQuery) => previousQuery?.queryKey[3] === profile.id ? previous : undefined
  });
  const refetchJobsFirstPage = useCallback(
    () => queryClient.fetchQuery({ ...backupJobsQueryOptions(operatorId, profile.id), staleTime: 0 }),
    [operatorId, profile.id, queryClient]
  );
  const refetchRestoresFirstPage = useCallback(
    () => queryClient.fetchQuery({ ...restoreJobsQueryOptions(operatorId, profile.id), staleTime: 0 }),
    [operatorId, profile.id, queryClient]
  );
  const jobsRecovery = useInvalidCursorRecovery({
    cursor: jobsPagination.cursor,
    error: jobs.error,
    reset: resetJobsPagination,
    refetchFirstPage: refetchJobsFirstPage
  });
  const restoresRecovery = useInvalidCursorRecovery({
    cursor: restoresPagination.cursor,
    error: restores.error,
    reset: resetRestoresPagination,
    refetchFirstPage: refetchRestoresFirstPage
  });
  const [runConfirmation, setRunConfirmation] = useState<RunConfirmation | null>(null);
  const [approval, setApproval] = useState<ApprovalConfirmation | null>(null);
  const requestIntent = useRef<{ key: string; intent: WriteIntent } | null>(null);
  const approvalIntent = useRef<{ key: string; intent: WriteIntent } | null>(null);

  const invalidate = async () => Promise.all([
    queryClient.invalidateQueries({ queryKey: opsQueryKeys.backups(operatorId) }),
    queryClient.invalidateQueries({ queryKey: opsQueryKeys.backupCoverage(operatorId, profile.id) }),
    queryClient.invalidateQueries({ queryKey: opsQueryKeys.backupJobs(operatorId, profile.id) }),
    queryClient.invalidateQueries({ queryKey: ['ops', operatorId, 'backup-set-candidates', profile.id] }),
    queryClient.invalidateQueries({ queryKey: opsQueryKeys.restoreJobs(operatorId, profile.id) })
  ]);
  const saveProfile = async (updated: BackupProfile) => {
    queryClient.setQueryData<BackupProfile[]>(opsQueryKeys.backups(operatorId), current => current?.map(item => item.id === updated.id ? updated : item));
    await invalidate();
  };
  const run = useMutation({
    mutationFn: ({ profileId, intent }: RunConfirmation) => api.runBackup(profileId, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => { await invalidate(); setRunConfirmation(null); }
  });
  const runResultJobs = run.data ?? [];
  const runIncompleteComponents = [...new Set(runResultJobs.filter(job => job.status !== 'Completed').map(job => job.component))];
  const runSucceeded = run.isSuccess && runResultJobs.length > 0 && runIncompleteComponents.length === 0;
  const runHasBlockingFailure = runResultJobs.some(job => job.status === 'Blocked' || job.status === 'Failed');
  const request = useMutation({
    mutationFn: ({ input, intent }: { input: RestoreRequestInput; intent: WriteIntent }) =>
      api.requestRestore(input.backupIds, input.scope, input.tenantId, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => {
      requestIntent.current = null;
      await invalidate();
    }
  });
  const approve = useMutation({
    mutationFn: ({ job, input, intent }: { job: RestoreJob; input: RestoreApprovalInput; intent: WriteIntent }) =>
      api.approveRestore(job.id, input.resolution, input.evidenceRef, input.verificationMode, { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async () => { approvalIntent.current = null; await invalidate(); setApproval(null); }
  });
  const approvalBackupIds = approval?.job.backupIds ?? [];
  const approvalEvidence = useQuery({
    queryKey: opsQueryKeys.restoreBackupEvidence(operatorId, profile.id, approvalBackupIds),
    queryFn: context => fetchRestoreBackupEvidence(profile.id, approvalBackupIds, context),
    enabled: Boolean(approval),
    retry: false
  });
  const runComponents = enabledProfileComponents(profile);
  const canRun = canWrite && profile.enabled && runComponents.length > 0;
  const requestRestore = (input: RestoreRequestInput) => {
    const key = JSON.stringify([profile.id, input]);
    if (!requestIntent.current || requestIntent.current.key !== key) requestIntent.current = { key, intent: createWriteIntent() };
    request.mutate({ input, intent: requestIntent.current.intent });
  };
  const submitApproval = (job: RestoreJob, input: RestoreApprovalInput) => {
    const key = JSON.stringify([job.id, input.resolution.trim(), input.evidenceRef.trim(), input.verificationMode]);
    if (!approvalIntent.current || approvalIntent.current.key !== key) approvalIntent.current = { key, intent: createWriteIntent() };
    approve.mutate({ job, input, intent: approvalIntent.current.intent });
  };
  const openApproval = (job: RestoreJob) => {
    if (isSelfApproval(job, operatorId)) return;
    if (job.status.toLowerCase() === 'approvalattempted' && !isOriginalApprover(job, operatorId)) return;
    approve.reset();
    approvalIntent.current = null;
    setApproval({ job });
  };
  const openRun = () => {
    if (!canRun) return;
    run.reset();
    setRunConfirmation({ profileId: profile.id, intent: createWriteIntent() });
  };
  const nextJobsPage = () => {
    jobsRecovery.clearSnapshotExpired();
    jobsPagination.nextPage(jobs.data?.next_cursor ?? null);
  };
  const previousJobsPage = () => {
    jobsRecovery.clearSnapshotExpired();
    jobsPagination.previousPage();
  };
  const nextRestoresPage = () => {
    restoresRecovery.clearSnapshotExpired();
    restoresPagination.nextPage(restores.data?.next_cursor ?? null);
  };
  const previousRestoresPage = () => {
    restoresRecovery.clearSnapshotExpired();
    restoresPagination.previousPage();
  };

  const [workspaceParams, setWorkspaceParams] = useSearchParams();
  const requestedWorkspace = workspaceParams.get('workspace');
  const workspace = requestedWorkspace === 'recovery' || requestedWorkspace === 'jobs' || requestedWorkspace === 'all' ? requestedWorkspace : 'profile';
  const showAll = workspace === 'all';

  return <Stack spacing={2.5}>
    <SegmentedControl value={workspace} ariaLabel={t('backupsPage.title')} onChange={value => {
      const next = new URLSearchParams(workspaceParams);
      next.set('workspace', value);
      setWorkspaceParams(next);
    }} options={[
      { value: 'profile', label: t('backupsPage.profileTitle') },
      { value: 'recovery', label: t('backupsPage.restoresTitle') },
      { value: 'jobs', label: t('backupsPage.jobsTitle') },
      { value: 'all', label: t('common.all') }
    ]} />
    {workspace === 'profile' || showAll ? <BackupProfileForm operatorId={operatorId} profile={profile} canWrite={canWrite} isMobile={isMobile} onSaved={saveProfile} /> : null}
    {workspace === 'recovery' || showAll ? <>
    <BackupCoveragePanel coverage={coverage} restores={restores} />
    <Grid columns={2}>
      <RestoreRequestCard operatorId={operatorId} profile={profile} coverage={coverage}
        canWrite={canWrite} isMobile={isMobile} isPending={request.isPending} error={request.error} success={request.isSuccess} onRequest={requestRestore} />
      <Stack spacing={1}>
        <RestoreJobsPanel restores={restores} profileId={profile.id} operatorId={operatorId} canWrite={canWrite} isMobile={isMobile}
          approvingId={approve.isPending ? approval?.job.id : undefined} snapshotExpired={restoresRecovery.snapshotExpired} onApprove={openApproval}
          pagination={{ page: restoresPagination.page, hasPrevious: restoresPagination.hasPrevious, onPrevious: previousRestoresPage, onNext: nextRestoresPage }} />
        <div role="status" aria-live="polite">
          {approve.isSuccess ? <StatusChip label={t('backupsPage.approveSuccess')} tone="success" /> : null}
        </div>
      </Stack>
    </Grid>
    </> : null}
    {workspace === 'jobs' || showAll ? <>
    <BackupJobsPanel jobs={jobs} profileId={profile.id} canRun={canRun} canWrite={canWrite} isMobile={isMobile}
      isRunPending={run.isPending} snapshotExpired={jobsRecovery.snapshotExpired} onRun={openRun}
      pagination={{ page: jobsPagination.page, hasPrevious: jobsPagination.hasPrevious, onPrevious: previousJobsPage, onNext: nextJobsPage }} />
    {runSucceeded ? <StatusChip label={t('backupsPage.runFinished')} tone="success" /> : null}
    {run.isSuccess && !runSucceeded ? <StatusChip tone={runHasBlockingFailure ? 'error' : 'warning'}
      label={t('backupsPage.runNeedsAttention', { components: runIncompleteComponents.length ? format.list(runIncompleteComponents.map(component => domainLabel(component))) : t('common.none') })} /> : null}
    </> : null}
    <ConfirmDialog open={Boolean(runConfirmation)} title={t('backupsPage.runJobs')}
      description={t('backupsPage.confirmRun', { profile: profile.id, deployment: profile.deploymentId, components: runComponents.length ? format.list(runComponents.map(component => domainLabel(component))) : t('backupsPage.noConfiguredComponents') })}
      confirmLabel={t('backupsPage.runJobs')} cancelLabel={t('common.cancel')} loading={run.isPending}
      onClose={() => { if (!run.isPending) setRunConfirmation(null); }} onConfirm={() => runConfirmation && run.mutate(runConfirmation)}>
      {run.error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(run.error, t)} /> : null}
    </ConfirmDialog>
    {approval ? <RestoreApprovalDialog key={approval.job.id} approval={approval.job} jobs={approvalEvidence.data ?? []} operatorId={operatorId}
      isMobile={isMobile} pending={approve.isPending} evidencePending={approvalEvidence.isFetching} evidenceError={approvalEvidence.error} error={approve.error}
      onClose={() => { if (!approve.isPending) { approvalIntent.current = null; setApproval(null); } }}
      onConfirm={input => submitApproval(approval.job, input)} /> : null}
  </Stack>;
}
