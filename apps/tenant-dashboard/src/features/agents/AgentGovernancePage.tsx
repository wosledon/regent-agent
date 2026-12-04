import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Button, Card, ConfirmDialog, ContentContainer, DetailList, FormField, Grid, MetricCard, PageHeader, SegmentedControl, Select, Stack, StatusChip, Text, TextInput, createUuidV4, type ChipTone } from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { api } from '../../lib/api-client/api';
import { useAuth } from '../../app/useAuth';
import { localizedNumberRangeError, localizedRequiredTextError } from '../../lib/localizedValidation';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { toFiniteNumber } from '../../lib/formatting';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';

interface DisclosureRequest { context: string }
type AgentConfirmation =
  | { kind: 'activatePrompt'; id: string; name: string }
  | { kind: 'activateSkill'; id: string; name: string }
  | { kind: 'publish'; assetType: 'Prompt' | 'Skill'; id: string; name: string }
  | { kind: 'review'; id: string; subject: string }
  | { kind: 'reassign' };

function agentStatusTone(status?: string): ChipTone {
  if (status === 'Active' || status === 'Approved' || status === 'Published') return 'success';
  if (status === 'Open' || status === 'Draft') return 'warning';
  if (status === 'Rejected' || status === 'Blocked') return 'error';
  return 'info';
}

export function AgentGovernancePage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { access, canWriteTenant, canActivateRestrictedTools, runWrite } = useTenantPermissions();
  const canSavePolicy = canWriteTenant;
  const writeDisabled = !canWriteTenant;
  const canAccessGovernance = access.authenticated && !access.restricted && access.sessionDataValid && access.capabilityDataValid;
  const memberRequiredMessage = t('access.permissionDenied.description');
  const runMember = <T,>(action: () => T): T => {
    if (!canAccessGovernance) throw new Error(memberRequiredMessage);
    return action();
  };
  const callerCapabilities = canAccessGovernance ? [...access.capabilities] : [];
  const actorName = session?.displayName ?? session?.email ?? '';
  const callerAuthority = JSON.stringify({
    role: session?.role ?? 'unknown', authMethod: session?.authMethod ?? 'unknown',
    sessionKind: session?.sessionKind ?? 'unknown', capabilities: callerCapabilities
  });
  const restrictedActivated = canActivateRestrictedTools;
  const governance = useQuery({ queryKey: ['task-governance'], queryFn: api.taskGovernance });
  const evolution = useQuery({ queryKey: ['agent-evolution'], queryFn: api.agentEvolution });
  const [taskType, setTaskType] = useState('engineering.implement');
  const [capabilities, setCapabilities] = useState('engineering.implement,test.execute');
  const [employeeId, setEmployeeId] = useState('');
  const [dimension, setDimension] = useState('engineering');
  const [modelScore, setModelScore] = useState('');
  const [historyScore, setHistoryScore] = useState('');
  const [toolFit, setToolFit] = useState('');
  const [contextFit, setContextFit] = useState('');
  const [confidence, setConfidence] = useState('');
  const [promptName, setPromptName] = useState('review');
  const [promptContent, setPromptContent] = useState(() => t('agentsPage.defaultPromptContent'));
  const [promptKind, setPromptKind] = useState('Operations');
  const [onboardingEmployeeId, setOnboardingEmployeeId] = useState('');
  const [onboardingPromptId, setOnboardingPromptId] = useState('');
  const [toolName, setToolName] = useState('research.search');
  const [level, setLevel] = useState('Primary');
  const [disclosureCapabilities, setDisclosureCapabilities] = useState('research.execute');

  const [disclosed, setDisclosed] = useState<{ request: DisclosureRequest; result: Awaited<ReturnType<typeof api.discloseTools>> } | null>(null);
  const [reviewSubject, setReviewSubject] = useState('');
  const [reviewAuthor, setReviewAuthor] = useState(session?.displayName ?? '');
  const [reviewApprover, setReviewApprover] = useState(session?.displayName ?? '');
  const [debateQuestion, setDebateQuestion] = useState('');
  const [debateDeadline, setDebateDeadline] = useState('');
  const [reassignTaskId, setReassignTaskId] = useState('');
  const [reassignEmployeeId, setReassignEmployeeId] = useState('');
  const [reassignApprovalId, setReassignApprovalId] = useState('');
  const [reassignReason, setReassignReason] = useState('');
  const [view, setView] = useState<'capability' | 'governance' | 'assets' | 'ledger'>('governance');
  const [confirmation, setConfirmation] = useState<AgentConfirmation | null>(null);
  const invalidate = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: ['task-governance'] }),
    queryClient.invalidateQueries({ queryKey: ['agent-evolution'] })
  ]);
  const registerType = useMutation({ mutationFn: () => runWrite(() => api.registerTaskType({ taskType, requiredCapabilities: capabilities.split(',').map(x => x.trim()).filter(Boolean), toolProfile: 'Primary', doneTemplate: '{}', version: 1 })), onSuccess: invalidate });
  const assess = useMutation({
    mutationFn: () => runWrite(() => api.assessCapability({
      employeeId, dimension, modelScore: Number(modelScore), historyScore: Number(historyScore),
      toolFit: Number(toolFit), contextFit: Number(contextFit), confidence: Number(confidence)
    })), onSuccess: invalidate
  });
  const createPrompt = useMutation({ mutationFn: () => runWrite(() => api.createPrompt(promptName, promptContent, promptKind)), onSuccess: async () => { setPromptContent(''); await invalidate(); } });
  const activatePrompt = useMutation({ mutationFn: (id: string) => runWrite(() => api.activatePrompt(id)), onSuccess: async () => { setConfirmation(null); await invalidate(); } });
  const activateSkill = useMutation({ mutationFn: (id: string) => runWrite(() => api.activateSkill(id)), onSuccess: async () => { setConfirmation(null); await invalidate(); } });
  const publishAsset = useMutation({
    mutationFn: ({ type, id, publisher }: { type: 'Prompt' | 'Skill'; id: string; publisher: string }) => runWrite(() => api.publishAgentAsset(type, id, publisher)),
    onSuccess: async () => { setConfirmation(null); await invalidate(); }
  });
  const onboarding = useMutation({ mutationFn: () => runWrite(() => api.createOnboardingBaseline(onboardingEmployeeId, onboardingPromptId)), onSuccess: invalidate });
  const setPolicy = useMutation({ mutationFn: () => runWrite(() => api.setToolPolicy({ toolName, level, requiredCapabilities: disclosureCapabilities.split(',').map(x => x.trim()).filter(Boolean), summary: 'Local governed tool' })), onSuccess: invalidate });
  const disclosureContext = useMemo(() => JSON.stringify([
    toolName, level, disclosureCapabilities, evolution.data?.toolPolicies,
    callerAuthority, restrictedActivated
  ]), [toolName, level, disclosureCapabilities, evolution.data?.toolPolicies,
    callerAuthority, restrictedActivated]);
  const disclosureRequest = useMemo<DisclosureRequest>(() => ({ context: disclosureContext }), [disclosureContext]);
  const disclose = useMutation({
    mutationFn: async (request: DisclosureRequest) => runMember(async () => ({ request, result: await api.discloseTools(callerCapabilities, restrictedActivated) })),
    onSuccess: setDisclosed
  });
  const createReview = useMutation({ mutationFn: () => runWrite(() => api.createReviewTask({ id: createUuidV4(), subjectId: reviewSubject.trim(), author: reviewAuthor.trim(), requiredQuorum: 2, findings: [], approvers: [], status: 'Open' })), onSuccess: invalidate });
  const approveReview = useMutation({ mutationFn: ({ id, approver }: { id: string; approver: string }) => runWrite(() => api.approveReviewTask(id, approver)), onSuccess: async () => { setConfirmation(null); await invalidate(); } });
  const createDebate = useMutation({
    mutationFn: () => runWrite(() => api.createDebate({ id: createUuidV4(), question: debateQuestion.trim(), options: ['Approve', 'Reject'], deadline: new Date(debateDeadline).toISOString(), decision: null, status: 'Open' })),
    onSuccess: async () => { setDebateQuestion(''); setDebateDeadline(''); await invalidate(); }
  });
  const reassign = useMutation({
    mutationFn: () => runWrite(() => api.reassignTask(reassignTaskId, reassignEmployeeId, reassignApprovalId, reassignReason.trim())),
    onSuccess: async () => { setConfirmation(null); setReassignReason(''); await invalidate(); }
  });
  const activatePromptFeedback = <LocalizedMutationFeedback mutation={activatePrompt} successMessage={t('agentsPage.promptActivated')} />;
  const activateSkillFeedback = <LocalizedMutationFeedback mutation={activateSkill} successMessage={t('agentsPage.skillActivated')} />;
  const publishAssetFeedback = <LocalizedMutationFeedback mutation={publishAsset} successMessage={t('agentsPage.assetPublished')} />;
  const approveReviewFeedback = <LocalizedMutationFeedback mutation={approveReview} successMessage={t('agentsPage.reviewApprovalRecorded')} />;
  const reassignFeedback = <LocalizedMutationFeedback mutation={reassign} successMessage={t('agentsPage.taskReassignedWithApproval')} />;
  const confirmationFeedback = confirmation?.kind === 'activatePrompt' ? activatePromptFeedback
    : confirmation?.kind === 'activateSkill' ? activateSkillFeedback
      : confirmation?.kind === 'publish' ? publishAssetFeedback
        : confirmation?.kind === 'review' ? approveReviewFeedback : reassignFeedback;
  if (governance.isLoading || evolution.isLoading) return <LocalizedLoadingState />;
  const error = governance.error ?? evolution.error;
  if (error) return <LocalizedErrorState error={error} />;
  const state = governance.data;
  const agentState = evolution.data;
  const assessmentError = localizedRequiredTextError(employeeId, t('common.employeeID'), t)
    ?? localizedRequiredTextError(dimension, t('agentsPage.dimension'), t)
    ?? localizedNumberRangeError(modelScore, t('agentsPage.modelScore01'), 0, 1, t)
    ?? localizedNumberRangeError(historyScore, t('agentsPage.historyScore01'), 0, 1, t)
    ?? localizedNumberRangeError(toolFit, t('agentsPage.toolFit01'), 0, 1, t)
    ?? localizedNumberRangeError(contextFit, t('agentsPage.contextFit01'), 0, 1, t)
    ?? localizedNumberRangeError(confidence, t('agentsPage.confidence01'), 0, 1, t);
  const debateTimestamp = debateDeadline ? new Date(debateDeadline).getTime() : Number.NaN;
  const debateError = localizedRequiredTextError(debateQuestion, t('agentsPage.debateQuestion'), t)
    ?? (!Number.isFinite(debateTimestamp) ? t('agentsPage.debateDeadlineInvalid') : null);
  const confirmationTitle = confirmation?.kind === 'activatePrompt' ? t('common.activate')
    : confirmation?.kind === 'activateSkill' ? t('common.activate')
      : confirmation?.kind === 'publish' ? t('common.publish')
        : confirmation?.kind === 'review' ? t('common.approve') : t('agentsPage.reassignWithApproval');
  const confirmationDescription = confirmation?.kind === 'activatePrompt' || confirmation?.kind === 'activateSkill' || confirmation?.kind === 'publish'
    ? `${confirmation.name}\n${confirmation.id}`
    : confirmation?.kind === 'review' ? confirmation.subject
      : confirmation?.kind === 'reassign' ? `${reassignTaskId} → ${reassignEmployeeId}\n${reassignReason}` : undefined;
  const confirmationLoading = confirmation?.kind === 'activatePrompt' ? activatePrompt.isPending
    : confirmation?.kind === 'activateSkill' ? activateSkill.isPending
      : confirmation?.kind === 'publish' ? publishAsset.isPending
        : confirmation?.kind === 'review' ? approveReview.isPending : reassign.isPending;
  const confirmAgentAction = () => {
    if (!canWriteTenant || !confirmation || confirmationLoading) return;
    if (confirmation.kind === 'activatePrompt') activatePrompt.mutate(confirmation.id);
    else if (confirmation.kind === 'activateSkill') activateSkill.mutate(confirmation.id);
    else if (confirmation.kind === 'publish' && actorName) publishAsset.mutate({ type: confirmation.assetType, id: confirmation.id, publisher: actorName });
    else if (confirmation.kind === 'review' && reviewApprover.trim()) approveReview.mutate({ id: confirmation.id, approver: reviewApprover.trim() });
    else if (confirmation.kind === 'reassign') reassign.mutate();
  };
  return <ContentContainer>
    <Stack spacing={3}>
      <PageHeader title={t('agentsPage.agentTaskGovernance')} description={t('agentsPage.capabilityScoringWorkLedgerReviewsDebatesPromptsSkillsAndToolDisclosure')} />
      <Grid columns={4}>
        <MetricCard label={t('agentsPage.workLedger')} value={state?.ledger?.length ?? 0} icon="agentGovernance" />
        <MetricCard label={t('agentsPage.reviewsAndDebates')} value={(state?.reviews?.length ?? 0) + (state?.debates?.length ?? 0)} icon="approval" tone={(state?.reviews?.length ?? 0) > 0 ? 'warning' : 'default'} />
        <MetricCard label={t('agentsPage.promptAndSkillEvolution')} value={(agentState?.prompts?.length ?? 0) + (agentState?.skills?.length ?? 0)} icon="knowledge" />
        <MetricCard label={t('agentsPage.toolDisclosure')} value={agentState?.toolPolicies?.length ?? 0} icon="governance" />
      </Grid>
      <Card padding="small" title={t('agentsPage.callerAuthorityReadOnly')} action={<StatusChip label={restrictedActivated ? t('agentsPage.active') : t('agentsPage.notActive')} tone={restrictedActivated ? 'success' : 'neutral'} />}>
        <DetailList dense columns={2} items={[
          { label: t('common.role'), value: t('agentsPage.roleAuthenticationSession', { value0: domainLabel(session?.role ?? 'unknown'), value1: domainLabel(session?.authMethod ?? 'unknown'), value2: domainLabel(session?.sessionKind ?? 'unknown') }) },
          { label: t('agentsPage.capabilities'), value: callerCapabilities.join(', ') || t('agentsPage.noExplicitCapabilities') },
          { label: t('agentsPage.restrictedActivation'), value: restrictedActivated ? t('agentsPage.active') : t('agentsPage.notActive') }
        ]} />
        <Text variant="caption">{t('agentsPage.thisIsSessionDerivedCallerAuthorityItDoesNotGrantCapabilitiesRequiredByA')}</Text>
      </Card>
      {!canWriteTenant ? <LocalizedReadOnlyNotice description={t('agentsPage.writeRequired')} /> : null}
      <SegmentedControl
        value={view}
        onChange={setView}
        ariaLabel={t('agentsPage.workspaceSections')}
        options={[
          { value: 'capability', label: t('agentsPage.taskTypeAndCapability') },
          { value: 'governance', label: t('agentsPage.governanceControls') },
          { value: 'assets', label: t('agentsPage.assetsAndBaselines') },
          { value: 'ledger', label: t('agentsPage.workLedger') }
        ]}
      />
      {view === 'capability' ? (
      <Grid columns={2}>
      <Card padding="small" title={t('agentsPage.taskTypeAndCapability')}>
        <FormField label={t('agentsPage.taskType')}><TextInput value={taskType} onChange={setTaskType} disabled={writeDisabled || registerType.isPending} /></FormField>
        <FormField label={t('agentsPage.requiredCapabilities')}><TextInput value={capabilities} onChange={setCapabilities} disabled={writeDisabled || registerType.isPending} /></FormField>
        <Button onClick={() => { if (canWriteTenant) registerType.mutate(); }} disabled={writeDisabled || registerType.isPending} loading={registerType.isPending}>{t('agentsPage.registerTaskType')}</Button>
        <FormField label={t('common.employeeID')}><TextInput value={employeeId} onChange={setEmployeeId} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.dimension')}><TextInput value={dimension} onChange={setDimension} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.modelScore01')}><TextInput value={modelScore} onChange={setModelScore} inputProps={{ inputMode: 'decimal' }} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.historyScore01')}><TextInput value={historyScore} onChange={setHistoryScore} inputProps={{ inputMode: 'decimal' }} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.toolFit01')}><TextInput value={toolFit} onChange={setToolFit} inputProps={{ inputMode: 'decimal' }} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.contextFit01')}><TextInput value={contextFit} onChange={setContextFit} inputProps={{ inputMode: 'decimal' }} disabled={writeDisabled || assess.isPending} /></FormField>
        <FormField label={t('agentsPage.confidence01')}><TextInput value={confidence} onChange={setConfidence} inputProps={{ inputMode: 'decimal' }} disabled={writeDisabled || assess.isPending} /></FormField>
        <Button tone="secondary" onClick={() => { if (canWriteTenant) assess.mutate(); }} disabled={writeDisabled || !!assessmentError || assess.isPending} loading={assess.isPending}>{t('agentsPage.assessCapability')}</Button>
        {assessmentError ? <Text color="error">{assessmentError}</Text> : null}
        <LocalizedMutationFeedback mutation={registerType} successMessage={t('agentsPage.taskTypeRegistered')} />
        <LocalizedMutationFeedback mutation={assess} successMessage={t('agentsPage.capabilityAssessmentRecorded')} />
        <LocalizedDataTable density="compact" rows={state?.capabilities ?? []} getRowId={row => `${row.employeeId}:${row.dimension}`} columns={[
          { id: 'employee', header: t('agentsPage.employee'), render: row => row.employeeId ?? '' },
          { id: 'dimension', header: t('agentsPage.dimension'), render: row => row.dimension ?? '' },
          { id: 'score', header: t('agentsPage.effective'), render: row => format.number(toFiniteNumber(row.effectiveScore)) }
        ]} />
      </Card>
      <Card padding="small" title={t('agentsPage.promptAndSkillEvolution')}>
        <FormField label={t('agentsPage.promptName')}><TextInput value={promptName} onChange={setPromptName} disabled={writeDisabled || createPrompt.isPending} /></FormField>
        <FormField label={t('agentsPage.promptContent')}><TextInput value={promptContent} onChange={setPromptContent} multiline minRows={2} disabled={writeDisabled || createPrompt.isPending} /></FormField>
        <Select label={t('agentsPage.promptKind')} value={promptKind} onChange={setPromptKind} options={['Recruitment', 'Onboarding', 'Operations'].map(value => ({ value, label: domainLabel(value) }))} disabled={writeDisabled || createPrompt.isPending} />
        <Button onClick={() => { if (canWriteTenant) createPrompt.mutate(); }} disabled={writeDisabled || !promptName.trim() || !promptContent.trim() || createPrompt.isPending} loading={createPrompt.isPending}>{t('agentsPage.createVersion')}</Button>
        <LocalizedMutationFeedback mutation={createPrompt} successMessage={t('agentsPage.promptVersionCreated')} />
        <LocalizedDataTable density="compact" rows={agentState?.prompts ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'name', header: t('agentsPage.prompt'), render: row => row.name ?? '' },
          { id: 'version', header: t('common.version'), render: row => format.number(toFiniteNumber(row.version)) },
          { id: 'kind', header: t('agentsPage.kind'), render: row => domainLabel(row.kind ?? 'Operations') },
          { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={agentStatusTone(row.status)} /> },
          { id: 'actions', header: t('common.actions'), render: row => <Stack direction="row" wrap>
            <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'activatePrompt', id: row.id ?? '', name: row.name ?? '' }); }} disabled={writeDisabled || row.status === 'Active' || activatePrompt.isPending || publishAsset.isPending} loading={activatePrompt.isPending && activatePrompt.variables === row.id}>{t('common.activate')}</Button>
            <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'publish', assetType: 'Prompt', id: row.id ?? '', name: row.name ?? '' }); }} disabled={writeDisabled || row.status !== 'Active' || activatePrompt.isPending || publishAsset.isPending} loading={publishAsset.isPending && publishAsset.variables?.type === 'Prompt' && publishAsset.variables.id === row.id}>{t('common.publish')}</Button>
          </Stack> }
        ]} />
        <LocalizedDataTable density="compact" rows={agentState?.skills ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'name', header: t('agentsPage.skill'), render: row => row.name ?? '' },
          { id: 'version', header: t('common.version'), render: row => format.number(toFiniteNumber(row.version)) },
          { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={agentStatusTone(row.status)} /> },
          { id: 'actions', header: t('common.actions'), render: row => <Stack direction="row" wrap>
            <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'activateSkill', id: row.id ?? '', name: row.name ?? '' }); }} disabled={writeDisabled || row.status === 'Active' || activateSkill.isPending || publishAsset.isPending} loading={activateSkill.isPending && activateSkill.variables === row.id}>{t('common.activate')}</Button>
            <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'publish', assetType: 'Skill', id: row.id ?? '', name: row.name ?? '' }); }} disabled={writeDisabled || row.status !== 'Active' || activateSkill.isPending || publishAsset.isPending} loading={publishAsset.isPending && publishAsset.variables?.type === 'Skill' && publishAsset.variables.id === row.id}>{t('common.publish')}</Button>
          </Stack> }
        ]} />
        {confirmation?.kind !== 'activatePrompt' ? activatePromptFeedback : null}
        {confirmation?.kind !== 'activateSkill' ? activateSkillFeedback : null}
        {confirmation?.kind !== 'publish' ? publishAssetFeedback : null}
      </Card>
    </Grid>
      ) : null}
    {view === 'governance' ? (
    <Grid columns={2}>
      <Card padding="small" title={t('agentsPage.toolDisclosure')}>
        <FormField label={t('agentsPage.toolName')}><TextInput value={toolName} onChange={setToolName} /></FormField>
        <Select label={t('agentsPage.level')} value={level} onChange={setLevel} options={['Primary', 'Auxiliary', 'Restricted', 'Forbidden'].map(value => ({ value, label: domainLabel(value) }))} />
        <FormField label={t('agentsPage.policyRequiredCapabilities')}><TextInput value={disclosureCapabilities} onChange={setDisclosureCapabilities} /></FormField>
        <Button onClick={() => { if (canSavePolicy) setPolicy.mutate(); }} disabled={!canSavePolicy || !toolName.trim() || setPolicy.isPending} loading={setPolicy.isPending}>{t('agentsPage.savePolicy')}</Button>
        <Text variant="caption">{t('agentsPage.policyRequiredCapabilitiesAreEvaluatedSeparatelyFromTheCallerAuthoritySh')}</Text>
        <Button tone="neutral" onClick={() => { if (canAccessGovernance) disclose.mutate(disclosureRequest); }} disabled={!canAccessGovernance || !toolName.trim() || disclose.isPending} loading={disclose.isPending}>{t('agentsPage.disclose')}</Button>
        <LocalizedMutationFeedback mutation={setPolicy} successMessage={t('agentsPage.toolPolicySaved')} />
        {disclose.isSuccess && disclosed?.request === disclosureRequest ? <StatusChip label={t('agentsPage.toolDisclosureEvaluated')} tone="success" /> : null}
        {disclose.error && disclose.variables === disclosureRequest ? <LocalizedMutationFeedback mutation={disclose} showSuccess={false} /> : null}
        {disclosed?.request === disclosureRequest ? disclosed.result.tools.map(tool => <Text key={tool.name}>{t('agentsPage.toolLevelName', { level: domainLabel(tool.level), name: tool.name })}</Text>) : null}
      </Card>
      <Card padding="small" title={t('agentsPage.reviewsAndDebates')}>
        <FormField label={t('agentsPage.reviewSubjectID')}><TextInput value={reviewSubject} onChange={setReviewSubject} disabled={writeDisabled || createReview.isPending} /></FormField>
        <FormField label={t('agentsPage.reviewAuthor')}><TextInput value={reviewAuthor} onChange={setReviewAuthor} disabled={writeDisabled || createReview.isPending} /></FormField>
        <Button onClick={() => { if (canWriteTenant) createReview.mutate(); }} disabled={writeDisabled || !reviewSubject.trim() || !reviewAuthor.trim() || createReview.isPending} loading={createReview.isPending}>{t('agentsPage.createReview')}</Button>
        <LocalizedMutationFeedback mutation={createReview} successMessage={t('agentsPage.reviewTaskCreated')} />
        <FormField label={t('agentsPage.reviewApprover')}><TextInput value={reviewApprover} onChange={setReviewApprover} disabled={writeDisabled || approveReview.isPending} /></FormField>
        <LocalizedDataTable density="compact" rows={state?.reviews ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'subject', header: t('agentsPage.subject'), render: row => row.subjectId ?? '' },
          { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={agentStatusTone(row.status)} /> },
          { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'review', id: row.id ?? '', subject: row.subjectId ?? '' }); }} disabled={writeDisabled || row.status === 'Approved' || !reviewApprover.trim() || approveReview.isPending} loading={approveReview.isPending && approveReview.variables?.id === row.id}>{t('common.approve')}</Button> }
        ]} />
        {confirmation?.kind !== 'review' ? approveReviewFeedback : null}
        <FormField label={t('agentsPage.debateQuestion')}><TextInput value={debateQuestion} onChange={setDebateQuestion} disabled={writeDisabled || createDebate.isPending} /></FormField>
        <FormField label={t('agentsPage.debateDeadline')}><TextInput value={debateDeadline} onChange={setDebateDeadline} type="datetime-local" disabled={writeDisabled || createDebate.isPending} /></FormField>
        <Button tone="secondary" onClick={() => { if (canWriteTenant) createDebate.mutate(); }} disabled={writeDisabled || !!debateError || createDebate.isPending} loading={createDebate.isPending}>{t('agentsPage.openDebate')}</Button>
        {debateError ? <Text color="error">{debateError}</Text> : null}
        <LocalizedMutationFeedback mutation={createDebate} successMessage={t('agentsPage.debateOpened')} />
        <LocalizedDataTable density="compact" rows={state?.debates ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'question', header: t('agentsPage.question'), render: row => row.question ?? '' },
          { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={agentStatusTone(row.status)} /> }
        ]} />
      </Card>
    </Grid>
      ) : null}
    {view === 'assets' ? (
    <Card padding="small" title={t('agentsPage.onboardingBaselineAndPublicAssets')}>
      <Stack spacing={2}>
        <FormField label={t('common.employeeID')}><TextInput value={onboardingEmployeeId} onChange={setOnboardingEmployeeId} disabled={writeDisabled || onboarding.isPending} /></FormField>
        <FormField label={t('agentsPage.activePromptBundleID')}><TextInput value={onboardingPromptId} onChange={setOnboardingPromptId} disabled={writeDisabled || onboarding.isPending} /></FormField>
        <Button tone="secondary" disabled={writeDisabled || !onboardingEmployeeId.trim() || !onboardingPromptId.trim() || onboarding.isPending} loading={onboarding.isPending} onClick={() => { if (canWriteTenant) onboarding.mutate(); }}>{t('agentsPage.createOnboardingBaseline')}</Button>
        <LocalizedMutationFeedback mutation={onboarding} successMessage={t('agentsPage.onboardingBaselineCreated')} />
        <LocalizedDataTable density="compact" rows={agentState?.onboardingBaselines ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'employee', header: t('agentsPage.employee'), render: row => row.employeeId ?? '' },
          { id: 'prompt', header: t('agentsPage.prompt'), render: row => row.promptBundleId ?? '' },
          { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={agentStatusTone(row.status)} /> }
        ]} />
        <LocalizedDataTable density="compact" rows={agentState?.publicAssets ?? []} getRowId={row => row.id ?? ''} columns={[
          { id: 'asset', header: t('agentsPage.asset'), render: row => `${row.assetType}:${row.assetId}` },
          { id: 'version', header: t('common.version'), render: row => format.number(toFiniteNumber(row.version)) },
          { id: 'publisher', header: t('agentsPage.publisher'), render: row => row.publishedBy ?? '' }
        ]} />
      </Stack>
    </Card>
      ) : null}
    {view === 'ledger' ? (
    <Stack spacing={2}>
    <Card padding="small" title={t('agentsPage.approvedTaskReassignment')}>
      <Stack spacing={2}>
        <FormField label={t('agentsPage.taskID')}><TextInput value={reassignTaskId} onChange={setReassignTaskId} disabled={writeDisabled || reassign.isPending} /></FormField>
        <FormField label={t('agentsPage.newEmployeeID')}><TextInput value={reassignEmployeeId} onChange={setReassignEmployeeId} disabled={writeDisabled || reassign.isPending} /></FormField>
        <FormField label={t('agentsPage.approvalID')}><TextInput value={reassignApprovalId} onChange={setReassignApprovalId} disabled={writeDisabled || reassign.isPending} /></FormField>
        <FormField label={t('common.reason')}><TextInput value={reassignReason} onChange={setReassignReason} multiline minRows={2} disabled={writeDisabled || reassign.isPending} /></FormField>
        <Button tone="secondary" disabled={writeDisabled || !reassignTaskId.trim() || !reassignEmployeeId.trim() || !reassignApprovalId.trim() || !reassignReason.trim() || reassign.isPending} loading={reassign.isPending} onClick={() => { if (canWriteTenant) setConfirmation({ kind: 'reassign' }); }}>{t('agentsPage.reassignWithApproval')}</Button>
        {confirmation?.kind !== 'reassign' ? reassignFeedback : null}
      </Stack>
    </Card>
    <Card padding="small" title={t('agentsPage.workLedger')}>
      <LocalizedDataTable density="compact" rows={state?.ledger ?? []} getRowId={row => row.id ?? ''} columns={[
        { id: 'employee', header: t('agentsPage.employee'), render: row => row.employeeId ?? '' },
        { id: 'task', header: t('common.task'), render: row => row.taskId ?? '' },
        { id: 'type', header: t('agentsPage.type'), render: row => row.taskType ?? '' },
        { id: 'score', header: t('agentsPage.weightedScore'), render: row => format.number(toFiniteNumber(row.weightedScore)) }
      ]} />
      </Card>
    </Stack>
      ) : null}
      <ConfirmDialog
        open={confirmation !== null && canWriteTenant}
        title={confirmationTitle}
        description={confirmationDescription}
        confirmLabel={confirmationTitle}
        cancelLabel={t('common.cancel')}
        tone={confirmation?.kind === 'review' || confirmation?.kind === 'reassign' ? 'danger' : 'primary'}
        loading={confirmationLoading}
        requireText={confirmation?.kind === 'review' ? confirmation.subject : confirmation?.kind === 'reassign' ? reassignTaskId : undefined}
        requireTextLabel={confirmation?.kind === 'review' ? t('common.typeToConfirm', { value: confirmation.subject }) : confirmation?.kind === 'reassign' ? t('common.typeToConfirm', { value: reassignTaskId }) : undefined}
        onConfirm={confirmAgentAction}
        onClose={() => { if (!confirmationLoading) setConfirmation(null); }}
      >
        <Stack spacing={2}>
          {confirmation?.kind === 'review' ? <FormField label={t('agentsPage.reviewApprover')}><TextInput value={reviewApprover} onChange={setReviewApprover} disabled={!canWriteTenant || approveReview.isPending} /></FormField> : null}
          {confirmation?.kind === 'publish' ? <Text variant="caption">{t('agentsPage.publisher')}: {actorName || t('common.notAvailable')}</Text> : null}
          {confirmationFeedback}
        </Stack>
      </ConfirmDialog>
    </Stack>
  </ContentContainer>;
}
