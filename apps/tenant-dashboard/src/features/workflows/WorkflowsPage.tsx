import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ConfirmDialog, ContentContainer, DetailList, FormField, FreshnessBadge, Grid,
  Icon, MetricCard, PageHeader, SectionHeader, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useAuth } from '../../app/useAuth';
import type { WorkflowDefinition, WorkflowRun } from '../../lib/domain-types';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedGenericReasonDefaults, localizedRequiredTextError, localizedSpecificTextError } from '../../lib/localizedValidation';

interface ReviewDraft {
  workflow: WorkflowDefinition;
  decision: string;
  reviewer: string;
  note: string;
}

export function WorkflowsPage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const { session } = useAuth();
  const { access, canWriteTenant, runWrite } = useTenantPermissions();
  const canRunWorkflows = access.authenticated && !access.restricted && access.sessionDataValid && access.capabilityDataValid;
  const memberRequiredMessage = t('access.permissionDenied.description');
  const runMember = <T,>(action: () => T): T => {
    if (!canRunWorkflows) throw new Error(memberRequiredMessage);
    return action();
  };
  const queryClient = useQueryClient();
  const [run, setRun] = useState<WorkflowRun | null>(null);
  const [name, setName] = useState('');
  const [steps, setSteps] = useState('');
  const [scopePositionId, setScopePositionId] = useState('');
  const [reviewDraft, setReviewDraft] = useState<ReviewDraft | null>(null);
  const { data, isLoading, error } = useQuery({ queryKey: ['workflows'], queryFn: api.workflows });
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['workflows'] });
  const capture = useMutation({
    mutationFn: () => runWrite(() => api.createWorkflow(name, steps.split('\n').map(value => value.trim()).filter(Boolean), scopePositionId)),
    onSuccess: async () => { setName(''); setSteps(''); setScopePositionId(''); await invalidate(); }
  });
  const nominate = useMutation({ mutationFn: (id: string) => runWrite(() => api.nominateWorkflow(id)), onSuccess: invalidate });
  const review = useMutation({
    mutationFn: ({ workflow, decision, reviewer, note }: ReviewDraft) => runWrite(() => api.reviewWorkflow(workflow.id, decision, reviewer.trim(), note.trim())),
    onSuccess: async () => { setReviewDraft(null); await invalidate(); }
  });
  const reviewFeedback = <LocalizedMutationFeedback mutation={review} successMessage={t('workflowsPage.workflowReviewRecorded')} />;
  const start = useMutation({ mutationFn: (id: string) => runMember(() => api.startWorkflow(id)), onSuccess: setRun });
  const advance = useMutation({ mutationFn: (id: string) => runMember(() => api.advanceWorkflow(id)), onSuccess: setRun });

  if (isLoading) return <LocalizedLoadingState />;
  if (error) return <LocalizedErrorState error={error} />;

  const workflows = data ?? [];
  const personalCount = workflows.filter(workflow => workflow.status === 'Personal').length;
  const nominatedCount = workflows.filter(workflow => workflow.status === 'Nominated').length;
  const runnableCount = workflows.filter(workflow => ['Active', 'Adopted', 'Pilot'].includes(workflow.status)).length;
  const runWorkflow = run ? workflows.find(workflow => workflow.id === run.workflowId) : undefined;
  const reviewError = reviewDraft ? localizedRequiredTextError(reviewDraft.reviewer, t('workflowsPage.reviewer'), t)
    ?? localizedSpecificTextError(reviewDraft.note, t('workflowsPage.reviewNote'), localizedGenericReasonDefaults(t), t) : null;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('workflowsPage.workflows')}
          description={t('workflowsPage.capturePersonalPracticeNominateItUpwardReviewImmutablyAndRunApprovedVers')}
          meta={<FreshnessBadge freshness="unknown" label={t('common.freshness.unknown')} />}
        />
        <Grid columns={4}>
          <MetricCard label={t('common.domain.personal')} value={format.number(personalCount)} icon="workflow" />
          <MetricCard label={t('common.domain.nominated')} value={format.number(nominatedCount)} tone={nominatedCount > 0 ? 'warning' : 'default'} icon="approval" />
          <MetricCard label={t('common.domain.active')} value={format.number(runnableCount)} tone="success" icon="workflow" />
          <MetricCard label={t('workflowsPage.currentRun')} value={run ? domainLabel(run.status) : t('common.notAvailable')} tone={run ? 'info' : 'default'} icon="activity" />
        </Grid>
        {!canWriteTenant ? <LocalizedReadOnlyNotice description={t('workflowsPage.writeRequired')} /> : null}
        <Grid columns={2}>
          <Card title={t('workflowsPage.capturePersonalWorkflow')} headingLevel="h2" padding="small">
            <Stack spacing={2}>
              <FormField label={t('common.name')}><TextInput value={name} onChange={setName} placeholder={t('workflowsPage.releaseChecklist')} disabled={!canWriteTenant || capture.isPending} /></FormField>
              <FormField label={t('workflowsPage.stepsOnePerLine')}><TextInput multiline minRows={4} value={steps} onChange={setSteps} placeholder={t('workflowsPage.stepsPlaceholder')} disabled={!canWriteTenant || capture.isPending} /></FormField>
              <FormField label={t('workflowsPage.scopePositionID')}><TextInput value={scopePositionId} onChange={setScopePositionId} disabled={!canWriteTenant || capture.isPending} /></FormField>
              <Stack direction="row" spacing={1.5} wrap alignItems="center">
                <Button size="small" disabled={!canWriteTenant || !name || !steps || !scopePositionId} loading={capture.isPending} onClick={() => capture.mutate()}>{t('workflowsPage.captureWorkflow')}</Button>
                <LocalizedMutationFeedback mutation={capture} successMessage={t('workflowsPage.workflowCaptured')} />
              </Stack>
            </Stack>
          </Card>
          <Card title={t('workflowsPage.reviewNomination')} headingLevel="h2" padding="small">
            <Text variant="secondary">{t('workflowsPage.useTheReviewActionOnANominatedVersionAdoptedAndPilotVersionsAreImmutable')}</Text>
          </Card>
        </Grid>
        <LocalizedMutationFeedback mutation={nominate} successMessage={t('workflowsPage.workflowNominated')} />
        {reviewDraft === null ? reviewFeedback : null}
        <LocalizedMutationFeedback mutation={start} showSuccess={false} />
        <Stack spacing={2}>
          <SectionHeader title={t('workflowsPage.workflows')} action={<StatusChip label={format.number(workflows.length)} tone={nominatedCount > 0 ? 'warning' : 'neutral'} />} />
          <Card padding="small">
            <LocalizedDataTable rows={workflows} getRowId={workflow => workflow.id} density="compact" minWidth={980} emptyTitle={t('workflowsPage.noWorkflows')} columns={[
              { id: 'workflow', header: t('common.name'), render: workflow => <Stack spacing={0.4}>
                <Text variant="bodyStrong">{t('workflowsPage.workflowTitle', { name: workflow.name, version: format.number(toFiniteNumber(workflow.version)) })}</Text>
                <StatusChip label={domainLabel(workflow.status)} tone={workflow.status === 'Rejected' ? 'error' : workflow.status === 'Personal' ? 'info' : 'success'} />
              </Stack> },
              { id: 'steps', header: t('workflowsPage.stepsOnePerLine'), render: workflow => workflow.steps.join(' → ') },
              { id: 'provenance', header: t('common.evidence'), render: workflow => <Stack spacing={0.25}>
                <Text variant="caption">{t('workflowsPage.authorScope', { value0: workflow.author ?? t('workflowsPage.system'), value1: workflow.scopePositionId ?? t('workflowsPage.company') })}</Text>
                <Text variant="caption">{t('common.created')}: {workflow.createdAt ? format.dateTime(workflow.createdAt) : t('common.notAvailable')}</Text>
              </Stack> },
              { id: 'review', header: t('common.review'), render: workflow => <Stack spacing={0.25}>
                <Text variant="caption">{workflow.reviewedBy ? t('workflowsPage.reviewedBy', { value0: workflow.reviewedBy }) : t('common.notAvailable')}</Text>
                <Text variant="secondary">{workflow.reviewNote ?? t('common.notAvailable')}</Text>
                <Text variant="caption">{workflow.reviewedAt ? format.dateTime(workflow.reviewedAt) : t('common.notAvailable')}</Text>
              </Stack> },
              { id: 'actions', header: t('common.actions'), render: workflow => {
                const canRun = ['Active', 'Adopted', 'Pilot'].includes(workflow.status);
                const nextAction = workflow.status === 'Personal' ? t('workflowsPage.nominate') : workflow.status === 'Nominated' ? t('common.review') : canRun ? t('workflowsPage.startRun') : domainLabel(workflow.status);
                return <Stack spacing={0.5}>
                  <Text variant="caption">{t('common.nextAction', { action: nextAction })}</Text>
                  <Stack direction="row" wrap spacing={0.5}>
                    {workflow.status === 'Personal' ? <Button tone="secondary" size="small" disabled={!canWriteTenant || nominate.isPending} onClick={() => {
                      if (canWriteTenant) nominate.mutate(workflow.id);
                    }} loading={nominate.isPending && nominate.variables === workflow.id}>{t('workflowsPage.nominate')}</Button> : null}
                    {workflow.status === 'Nominated' ? <Button size="small" disabled={!canWriteTenant || review.isPending} onClick={() => {
                      if (canWriteTenant) setReviewDraft({ workflow, decision: 'Adopt', reviewer: session?.displayName ?? session?.email ?? '', note: '' });
                    }}>{t('common.review')}</Button> : null}
                    {canRun ? <Button tone="neutral" size="small" disabled={!canRunWorkflows || start.isPending} onClick={() => {
                      if (canRunWorkflows) start.mutate(workflow.id);
                    }} loading={start.isPending && start.variables === workflow.id}>{t('workflowsPage.startRun')}</Button> : null}
                  </Stack>
                </Stack>;
              } }
            ]} />
          </Card>
        </Stack>
        {run ? (
          <Stack spacing={2}>
            <SectionHeader title={t('workflowsPage.currentRun')} action={<StatusChip label={domainLabel(run.status)} tone="info" />} />
            <Card padding="small">
              <Stack spacing={2}>
                <DetailList dense columns={2} items={[
                  { label: t('common.status'), value: domainLabel(run.status) },
                  { label: t('common.next'), value: format.number(run.currentStep + 1) },
                  { label: t('common.name'), value: runWorkflow?.name ?? t('common.notAvailable') },
                  { label: t('common.version'), value: runWorkflow ? format.number(toFiniteNumber(runWorkflow.version)) : t('common.notAvailable') }
                ]} />
                {runWorkflow ? <Stack spacing={1.25}>
                  {runWorkflow.steps.map((step, index) => {
                    const stepStatus = index < run.currentStep ? 'Completed' : index === run.currentStep ? 'Running' : 'Pending';
                    return <Stack key={`${step}-${index}`} direction="row" spacing={1.5} alignItems="flex-start">
                      <Icon name={stepStatus === 'Completed' ? 'check' : stepStatus === 'Running' ? 'clock' : 'workflow'} sx={{ mt: 0.25 }} />
                      <Stack sx={{ flex: 1, minWidth: 0 }}><Text variant="caption">{format.number(index + 1)}</Text><Text variant="bodyStrong">{step}</Text></Stack>
                      <StatusChip label={domainLabel(stepStatus)} tone={stepStatus === 'Completed' ? 'success' : stepStatus === 'Running' ? 'info' : 'neutral'} />
                    </Stack>;
                  })}
                </Stack> : null}
                <Stack direction="row" spacing={1.5} wrap alignItems="center">
                  <Button size="small" disabled={!canRunWorkflows || advance.isPending} onClick={() => {
                    if (canRunWorkflows) advance.mutate(run.id);
                  }} loading={advance.isPending}>{t('workflowsPage.advance')}</Button>
                  <LocalizedMutationFeedback mutation={advance} showSuccess={false} />
                </Stack>
              </Stack>
            </Card>
          </Stack>
        ) : null}
        <ConfirmDialog
          open={reviewDraft !== null}
          title={t('common.review')}
          description={reviewDraft ? `${t('workflowsPage.workflowTitle', { name: reviewDraft.workflow.name, version: format.number(toFiniteNumber(reviewDraft.workflow.version)) })}\n${reviewDraft.workflow.steps.join(' → ')}` : undefined}
          confirmLabel={t('common.review')}
          cancelLabel={t('common.cancel')}
          loading={review.isPending}
          onConfirm={() => { if (canWriteTenant && reviewDraft && !reviewError && !review.isPending) review.mutate(reviewDraft); }}
          onClose={() => { if (!review.isPending) setReviewDraft(null); }}
        >
          <Stack spacing={2}>
            <Select label={t('common.decision')} value={reviewDraft?.decision ?? 'Adopt'} onChange={decision => setReviewDraft(current => current ? { ...current, decision } : current)} disabled={!canWriteTenant || review.isPending} options={['Adopt', 'Pilot', 'Reject'].map(value => ({ value, label: domainLabel(value) }))} />
            <FormField label={t('workflowsPage.reviewer')}><TextInput value={reviewDraft?.reviewer ?? ''} onChange={reviewer => setReviewDraft(current => current ? { ...current, reviewer } : current)} disabled={!canWriteTenant || review.isPending} /></FormField>
            <FormField label={t('workflowsPage.reviewNote')} error={reviewError ?? undefined}><TextInput value={reviewDraft?.note ?? ''} onChange={note => setReviewDraft(current => current ? { ...current, note } : current)} multiline minRows={2} disabled={!canWriteTenant || review.isPending} /></FormField>
            {reviewError ? <Text color="error">{reviewError}</Text> : null}
            {reviewFeedback}
          </Stack>
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
