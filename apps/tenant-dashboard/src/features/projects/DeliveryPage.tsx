import { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useParams } from 'react-router-dom';
import {
  Button,
  Card,
  ConfirmDialog,
  ContentContainer,
  DetailList,
  EmptyState,
  FormField,
  Grid,
  PageHeader,
  SegmentedControl,
  SectionHeader,
  Select,
  Stack,
  StatusChip,
  Text,
  TextInput,
  createUuidV4,
  type ChipTone
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedCount } from '../../lib/localizedCount';
import { localizedNumberRangeError, localizedRequiredTextError } from '../../lib/localizedValidation';

const deliveryStatusTone: Record<string, ChipTone> = {
  accepted: 'success',
  completed: 'success',
  done: 'success',
  live: 'success',
  resolved: 'success',
  ready: 'info',
  inreview: 'info',
  verifying: 'info',
  draft: 'neutral',
  backlog: 'neutral',
  new: 'warning',
  readyforretest: 'warning',
  reopened: 'error',
  failed: 'error',
  blocked: 'error',
  cancelled: 'error'
};

const severityTone: Record<string, ChipTone> = {
  P0: 'error',
  P1: 'warning',
  P2: 'info',
  P3: 'neutral'
};

function statusTone(status?: string): ChipTone {
  return deliveryStatusTone[status?.toLowerCase() ?? ''] ?? 'info';
}

export function DeliveryPage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const { projectId = '' } = useParams();
  const queryClient = useQueryClient();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const writeDisabled = !canWriteTenant;
  const delivery = useQuery({
    queryKey: ['delivery', projectId],
    queryFn: () => api.delivery(projectId)
  });
  const [view, setView] = useState<'research' | 'plan' | 'acceptance'>('research');
  const [researchStep, setResearchStep] = useState<'findings' | 'brief' | 'records'>('findings');
  const [claim, setClaim] = useState('');
  const [sourceA, setSourceA] = useState('');
  const [sourceB, setSourceB] = useState('');
  const [keyClaim, setKeyClaim] = useState('false');
  const [title, setTitle] = useState('');
  const [problem, setProblem] = useState('');
  const [scope, setScope] = useState('');
  const [criteria, setCriteria] = useState('');
  const [priority, setPriority] = useState('P1');
  const [briefTitle, setBriefTitle] = useState('');
  const [briefProblem, setBriefProblem] = useState('');
  const [mvpScope, setMvpScope] = useState('');
  const [successMetrics, setSuccessMetrics] = useState('success_rate>=95%');
  const [findingIds, setFindingIds] = useState('');
  const [briefId, setBriefId] = useState('');
  const [decision, setDecision] = useState('Go');
  const [rationale, setRationale] = useState('');
  const [evidenceIds, setEvidenceIds] = useState('');
  const [reround, setReround] = useState('0');
  const [defectTitle, setDefectTitle] = useState('');
  const [defectSteps, setDefectSteps] = useState('');
  const [defectSeverity, setDefectSeverity] = useState('P2');
  const [defectRequirementId, setDefectRequirementId] = useState('');
  const [fixTarget, setFixTarget] = useState<{ id: string; title: string } | null>(null);
  const [fixEvidenceId, setFixEvidenceId] = useState('');
  const [fixEvidenceKind, setFixEvidenceKind] = useState('test');
  const [fixEvidenceLocation, setFixEvidenceLocation] = useState('');
  const [version, setVersion] = useState('v1.0.0');
  const [artifactRef, setArtifactRef] = useState('artifact:release');
  const [acceptanceRequirement, setAcceptanceRequirement] = useState('');
  const [acceptanceId, setAcceptanceId] = useState(createUuidV4);
  const [acceptanceEvidenceId, setAcceptanceEvidenceId] = useState('');
  const [acceptanceEvidenceKind, setAcceptanceEvidenceKind] = useState('report');
  const [acceptanceEvidenceLocation, setAcceptanceEvidenceLocation] = useState('');
  const acceptanceSubmitting = useRef(false);
  const [releaseConfirmOpen, setReleaseConfirmOpen] = useState(false);
  const [terminateConfirmOpen, setTerminateConfirmOpen] = useState(false);

  const [functionalScore, setFunctionalScore] = useState('');
  const [usabilityScore, setUsabilityScore] = useState('');
  const [designScore, setDesignScore] = useState('');
  const [accessibilityScore, setAccessibilityScore] = useState('');
  const [observedReleaseId, setObservedReleaseId] = useState('');
  const [releaseHealthy, setReleaseHealthy] = useState('true');
  const [metricsJson, setMetricsJson] = useState('{"error_rate":0.01}');
  const [terminationOutcome, setTerminationOutcome] = useState('');
  const [whatWorked, setWhatWorked] = useState('');
  const [whatFailed, setWhatFailed] = useState('');
  const [lessons, setLessons] = useState('');
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['delivery', projectId] });

  const addFinding = useMutation({
    mutationFn: () =>
      runWrite(() => api.addFinding(projectId, {
        id: createUuidV4(),
        claim,
        keyClaim: keyClaim === 'true',
        counterEvidence: null,
        sources: [
          { id: sourceA, kind: 'research', location: sourceA },
          ...(sourceB ? [{ id: sourceB, kind: 'research', location: sourceB }] : [])
        ]
      })),
    onSuccess: async () => {
      setClaim('');
      setSourceA('');
      setSourceB('');
      await invalidate();
    }
  });
  const addRequirement = useMutation({
    mutationFn: () =>
      runWrite(() => api.createRequirement(projectId, {
        id: createUuidV4(),
        title,
        problem,
        scope,
        priority,
        status: 'Draft',
        acceptanceCriteria: criteria
          .split('\n')
          .map((value) => value.trim())
          .filter(Boolean),
        version: 1,
        totalWeight: 0
      })),
    onSuccess: async () => {
      setTitle('');
      setProblem('');
      setScope('');
      setCriteria('');
      await invalidate();
    }
  });
  const createBrief = useMutation({
    mutationFn: () =>
      runWrite(() => api.createBrief(projectId, {
        id: createUuidV4(),
        title: briefTitle,
        problem: briefProblem,
        mvpScope: mvpScope
          .split(',')
          .map((value) => value.trim())
          .filter(Boolean),
        successMetrics: Object.fromEntries(
          successMetrics
            .split('\n')
            .map((line) => line.split('='))
            .filter((parts) => parts.length === 2)
            .map((parts) => [parts[0].trim(), parts[1].trim()])
        ),
        findingIds: findingIds
          .split(',')
          .map((value) => value.trim())
          .filter(Boolean),
        version: 1
      })),
    onSuccess: async () => {
      setBriefTitle('');
      setBriefProblem('');
      setMvpScope('');
      await invalidate();
    }
  });
  const decide = useMutation({
    mutationFn: () =>
      runWrite(() => api.decideBrief(
        projectId,
        briefId,
        decision,
        rationale,
        evidenceIds
          .split(',')
          .map((value) => value.trim())
          .filter(Boolean),
        Number(reround)
      )),
    onSuccess: invalidate
  });
  const makeReady = useMutation({
    mutationFn: (requirementId: string) => runWrite(() => api.readyRequirement(projectId, requirementId, 6)),
    onSuccess: invalidate
  });
  const createPlan = useMutation({
    mutationFn: async (requirementId: string) => {
      const requirement = delivery.data?.requirements?.find((item) => item.id === requirementId);
      if (!requirement) throw new Error(t('deliveryPage.requirementNotFound'));
      const acceptanceCriteria = requirement.acceptanceCriteria ?? [];
      const tasks = Array.from({ length: 3 }, (_, index) => ({
        id: createUuidV4(),
        projectId,
        requirementId,
        title: t('deliveryPage.generatedTaskTitle', {
          requirement: requirement.title ?? t('deliveryPage.requirement'),
          step: format.number(index + 1)
        }),
        taskType: 'engineering.implement',
        requiredCapabilitiesJson: JSON.stringify(['engineering.implement']),
        dependsOn: [],
        weight: 2,
        status: 'Backlog',
        author: '',
        assignee: 'Controller',
        validator: null,
        acceptanceCriteria
      }));
      return runWrite(() => api.proposePlan(projectId, {
        id: createUuidV4(),
        requirementId,
        requirementVersion: requirement.version ?? 1,
        tasks,
        validationErrors: [],
        status: 'Draft',
        riskLevel: 'Low',
        approvalId: null,
        approvedBy: null
      }));
    },
    onSuccess: invalidate
  });
  const approvePlan = useMutation({
    mutationFn: (planId: string) => runWrite(() => api.approvePlan(projectId, planId)),
    onSuccess: invalidate
  });
  const reportDefect = useMutation({
    mutationFn: () =>
      runWrite(() => api.reportDefect(projectId, {
        id: createUuidV4(),
        projectId,
        requirementId: defectRequirementId,
        taskId: null,
        title: defectTitle,
        severity: defectSeverity,
        status: 'New',
        reproductionSteps: defectSteps,
        reportedBy: '',
        fixer: null,
        retester: null,
        evidence: []
      })),
    onSuccess: async () => {
      setDefectTitle('');
      setDefectSteps('');
      await invalidate();
    }
  });
  const release = useMutation({
    mutationFn: () => runWrite(() => api.releaseProject(projectId, version, artifactRef)),
    onSuccess: async () => { setReleaseConfirmOpen(false); await invalidate(); }
  });
  const fixDefect = useMutation({
    mutationFn: ({ id, evidence }: { id: string; evidence: { id: string; kind: string; location: string } }) =>
      runWrite(() => api.fixDefect(projectId, id, evidence)),
    onSuccess: async () => {
      setFixTarget(null);
      setFixEvidenceId('');
      setFixEvidenceLocation('');
      await invalidate();
    }
  });
  const retest = useMutation({
    mutationFn: (id: string) => runWrite(() => api.retestDefect(projectId, id, true)),
    onSuccess: invalidate
  });
  const acceptance = useMutation({
    mutationFn: () =>
      runWrite(() => api.addAcceptanceReport(projectId, {
        id: acceptanceId,
        requirementId: acceptanceRequirement,
        functionalScore: Number(functionalScore),
        usabilityScore: Number(usabilityScore),
        designScore: Number(designScore),
        accessibilityScore: Number(accessibilityScore),
        evidence: [{
          id: acceptanceEvidenceId.trim(),
          kind: acceptanceEvidenceKind.trim(),
          location: acceptanceEvidenceLocation.trim()
        }]
      })),
    onSuccess: async () => {
      setAcceptanceRequirement('');
      setFunctionalScore('');
      setUsabilityScore('');
      setDesignScore('');
      setAccessibilityScore('');
      setAcceptanceEvidenceId('');
      setAcceptanceEvidenceKind('report');
      setAcceptanceEvidenceLocation('');
      setAcceptanceId(createUuidV4());
      await invalidate().catch(() => undefined);
    },
    onSettled: () => { acceptanceSubmitting.current = false; }
  });
  const observe = useMutation({
    mutationFn: () => runWrite(() => api.observeRelease(projectId, observedReleaseId, releaseHealthy === 'true', metricsJson)),
    onSuccess: invalidate
  });
  const terminate = useMutation({
    mutationFn: () =>
      runWrite(() => api.terminateProject(projectId, {
        id: createUuidV4(),
        outcome: terminationOutcome,
        whatWorked,
        whatFailed,
        lessons: lessons
          .split('\n')
          .map((value) => value.trim())
          .filter(Boolean)
      })),
    onSuccess: async () => { setTerminateConfirmOpen(false); await invalidate(); }
  });
  const releaseFeedback = <LocalizedMutationFeedback mutation={release} successMessage={t('deliveryPage.releaseGateCompleted')} />;
  const terminateFeedback = <LocalizedMutationFeedback mutation={terminate} successMessage={t('deliveryPage.projectTerminated')} />;
  const fixDefectFeedback = <LocalizedMutationFeedback mutation={fixDefect} successMessage={t('deliveryPage.defectMarkedFixed')} />;

  if (delivery.isLoading) return <LocalizedLoadingState />;
  if (delivery.error) return <LocalizedErrorState error={delivery.error} />;
  const state = delivery.data;
  if (!state) return <EmptyState title={t('deliveryPage.noDeliveryData')} description={t('common.notAvailable')} />;
  const requirementOptions = [
    { value: '', label: t('deliveryPage.selectRequirement') },
    ...(state.requirements ?? []).map(item => ({ value: item.id ?? '', label: item.title ?? '' }))
  ];
  const defectError = !state.requirements?.some(item => item.id === defectRequirementId)
    ? t('deliveryPage.selectRequirement')
    : localizedRequiredTextError(defectTitle, t('deliveryPage.defectTitle'), t)
      ?? localizedRequiredTextError(defectSteps, t('deliveryPage.reproductionSteps'), t);
  const fixError = localizedRequiredTextError(fixEvidenceId, t('deliveryPage.evidenceID'), t)
    ?? localizedRequiredTextError(fixEvidenceKind, t('deliveryPage.evidenceKind'), t)
      ?? localizedRequiredTextError(fixEvidenceLocation, t('deliveryPage.evidenceLocation'), t);
  const acceptanceError = !state.requirements?.some(item => item.id === acceptanceRequirement)
    ? t('deliveryPage.selectRequirement')
    : localizedNumberRangeError(functionalScore, t('deliveryPage.functionalScore'), 0, 100, t)
      ?? localizedNumberRangeError(usabilityScore, t('deliveryPage.usabilityScore'), 0, 100, t)
      ?? localizedNumberRangeError(designScore, t('deliveryPage.designScore'), 0, 100, t)
      ?? localizedNumberRangeError(accessibilityScore, t('deliveryPage.accessibilityScore'), 0, 100, t)
      ?? localizedRequiredTextError(acceptanceEvidenceId, t('deliveryPage.evidenceID'), t)
      ?? localizedRequiredTextError(acceptanceEvidenceKind, t('deliveryPage.evidenceKind'), t)
      ?? localizedRequiredTextError(acceptanceEvidenceLocation, t('deliveryPage.evidenceLocation'), t);
  const submitAcceptance = () => {
    if (!canWriteTenant || acceptanceSubmitting.current || acceptance.isPending || acceptanceError) return;
    acceptanceSubmitting.current = true;
    acceptance.mutate();
  };

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('deliveryPage.deliveryLifecycle')}
          description={t('deliveryPage.evidenceGatedResearchRequirementsReviewsAcceptanceAndRelease')}
        />
        {writeDisabled ? <LocalizedReadOnlyNotice /> : null}
        {view === 'research' && researchStep === 'records' ? <Card title={t('deliveryPage.evidenceSummary')} headingLevel="h2">
          <DetailList
            columns={2}
            dense
            items={[
              {
                label: t('deliveryPage.researchFindings'),
                value: t('deliveryPage.findingsReviews', {
                  findings: localizedCount(t, format, 'deliveryPage.findingCount', state.findings?.length ?? 0),
                  reviews: localizedCount(t, format, 'deliveryPage.reviewCount', state.reviews?.length ?? 0)
                })
              },
              {
                label: t('deliveryPage.independentAcceptance'),
                value: t('deliveryPage.acceptanceReportsDoneEvidenceRecords', {
                  reports: localizedCount(t, format, 'deliveryPage.acceptanceReportCount', state.acceptanceReports?.length ?? 0),
                  records: localizedCount(t, format, 'deliveryPage.doneEvidenceRecordCount', state.evidence?.length ?? 0)
                })
              },
              {
                label: t('deliveryPage.requirements'),
                value: format.number(state.requirements?.length ?? 0)
              },
              {
                label: t('deliveryPage.defect'),
                value: format.number(state.defects?.length ?? 0)
              },
              {
                label: t('common.release'),
                value: format.number(state.releases?.length ?? 0)
              }
            ]}
          />
        </Card> : null}
        <SegmentedControl
          value={view}
          onChange={setView}
          ariaLabel={t('deliveryPage.workspaceSections')}
          options={[
            { value: 'research', label: t('deliveryPage.researchBrief') },
            { value: 'plan', label: t('deliveryPage.planDelivery') },
            { value: 'acceptance', label: t('deliveryPage.acceptanceRelease') }
          ]}
        />
        {view === 'research' ? <SegmentedControl
          value={researchStep}
          onChange={setResearchStep}
          ariaLabel={t('deliveryPage.workspaceSections')}
          options={[
            { value: 'findings', label: t('deliveryPage.researchFinding') },
            { value: 'brief', label: t('deliveryPage.productBrief') },
            { value: 'records', label: t('deliveryPage.evidenceSummary') }
          ]}
        /> : null}
        {view === 'research' && researchStep === 'findings' ? (
        <>
        <SectionHeader title={t('deliveryPage.researchFindings')} />
        <Stack direction="row" spacing={2} wrap alignItems="stretch">
          <Stack flex="1 1 420px">
            <Card>
              <FormField label={t('deliveryPage.claim')}>
                <TextInput value={claim} onChange={setClaim} placeholder={t('deliveryPage.usersNeedDeterministicApproval')} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.sourceA')}>
                <TextInput value={sourceA} onChange={setSourceA} placeholder={t('deliveryPage.interviewOwner1')} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.sourceB')}>
                <TextInput value={sourceB} onChange={setSourceB} placeholder={t('deliveryPage.surveyApproval1')} disabled={writeDisabled} />
              </FormField>
              <Select
                label={t('deliveryPage.keyClaim')}
                value={keyClaim}
                onChange={setKeyClaim}
                disabled={writeDisabled}
                options={[
                  { value: 'false', label: t('common.no') },
                  {
                    value: 'true',
                    label: t('deliveryPage.yesTwoSourcesRequired')
                  }
                ]}
              />
              <Button
                onClick={() => { if (canWriteTenant) addFinding.mutate(); }}
                disabled={writeDisabled || !claim || !sourceA || (keyClaim === 'true' && !sourceB)}
                loading={addFinding.isPending}
              >
                {t('deliveryPage.addFinding')}
              </Button>
              <LocalizedMutationFeedback mutation={addFinding} successMessage={t('deliveryPage.researchFindingAdded')} />
            </Card>
          </Stack>
          <Stack flex="1 1 420px">
            <Card title={t('deliveryPage.requirement')} headingLevel="h3">
              <FormField label={t('common.title')}>
                <TextInput value={title} onChange={setTitle} placeholder={t('deliveryPage.approvalDecisionFlow')} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.problem')}>
                <TextInput value={problem} onChange={setProblem} placeholder={t('deliveryPage.ownersNeedExplicitControl')} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('common.scope')}>
                <TextInput value={scope} onChange={setScope} placeholder={t('deliveryPage.tenantDashboard')} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.acceptanceCriteriaOnePerLine')}>
                <TextInput
                  value={criteria}
                  onChange={setCriteria}
                  disabled={writeDisabled}
                  multiline
                  minRows={3}
                  placeholder={t('deliveryPage.acceptanceCriteriaPlaceholder')}
                />
              </FormField>
              <Select
                label={t('common.priority')}
                value={priority}
                onChange={setPriority}
                disabled={writeDisabled}
                options={['P0', 'P1', 'P2'].map((value) => ({
                  value,
                  label: domainLabel(value)
                }))}
              />
              <Button
                onClick={() => { if (canWriteTenant) addRequirement.mutate(); }}
                disabled={writeDisabled || !title || !problem || !scope || !criteria}
                loading={addRequirement.isPending}
              >
                {t('deliveryPage.createRequirement')}
              </Button>
              <LocalizedMutationFeedback mutation={addRequirement} successMessage={t('deliveryPage.requirementCreated')} />
            </Card>
          </Stack>
        </Stack>
        </> ) : null}
        {view === 'research' && researchStep === 'brief' ? (
        <>
        <SectionHeader title={t('deliveryPage.productBrief')} />
        <Stack direction="row" spacing={2} wrap alignItems="stretch">
          <Stack flex="1 1 420px">
            <Card>
              <FormField label={t('deliveryPage.briefTitle')}>
                <TextInput value={briefTitle} onChange={setBriefTitle} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.problem')}>
                <TextInput value={briefProblem} onChange={setBriefProblem} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.mVPScopeCommaSeparated')}>
                <TextInput value={mvpScope} onChange={setMvpScope} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.successMetricsKeyValuePerLine')}>
                <TextInput value={successMetrics} onChange={setSuccessMetrics} multiline minRows={2} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.findingIDs')}>
                <TextInput value={findingIds} onChange={setFindingIds} disabled={writeDisabled} />
              </FormField>
              <Button
                onClick={() => { if (canWriteTenant) createBrief.mutate(); }}
                disabled={writeDisabled || !briefTitle || !briefProblem || !mvpScope || !successMetrics}
                loading={createBrief.isPending}
              >
                {t('deliveryPage.createBrief')}
              </Button>
              <LocalizedMutationFeedback mutation={createBrief} successMessage={t('deliveryPage.productBriefCreated')} />
            </Card>
          </Stack>
          <Stack flex="1 1 420px">
            <Card title={t('deliveryPage.goNoGoDecision')} headingLevel="h3">
              <Select
                label={t('deliveryPage.brief')}
                value={briefId}
                onChange={setBriefId}
                disabled={writeDisabled}
                options={[
                  { value: '', label: t('deliveryPage.selectBrief') },
                  ...(state.briefs ?? []).map((brief) => ({
                    value: brief.id ?? '',
                    label: brief.title ?? ''
                  }))
                ]}
              />
              <Select
                label={t('common.decision')}
                value={decision}
                onChange={setDecision}
                disabled={writeDisabled}
                options={[
                  { value: 'Go', label: t('deliveryPage.go') },
                  { value: 'NoGo', label: t('deliveryPage.noGo') }
                ]}
              />
              <FormField label={t('deliveryPage.rationale')}>
                <TextInput value={rationale} onChange={setRationale} multiline minRows={2} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.evidenceIDs')}>
                <TextInput value={evidenceIds} onChange={setEvidenceIds} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.reround')}>
                <TextInput value={reround} onChange={setReround} disabled={writeDisabled} />
              </FormField>
              <Button
                tone="secondary"
                onClick={() => { if (canWriteTenant) decide.mutate(); }}
                disabled={writeDisabled || !briefId || !rationale || !evidenceIds}
                loading={decide.isPending}
              >
                {t('deliveryPage.recordDecision')}
              </Button>
              <LocalizedMutationFeedback mutation={decide} successMessage={t('deliveryPage.briefDecisionRecorded')} />
            </Card>
          </Stack>
        </Stack>
        </> ) : null}
        {view === 'research' && researchStep === 'records' ? (
        <>
        <SectionHeader title={t('deliveryPage.researchFindings')} />
        <Card>
          <LocalizedDataTable
            rows={state.findings ?? []}
            getRowId={(row) => row.id ?? ''}
            density="compact"
            columns={[
              {
                id: 'claim',
                header: t('deliveryPage.claim'),
                render: (row) => row.claim ?? ''
              },
              {
                id: 'sources',
                header: t('deliveryPage.sources'),
                render: (row) => (row.sources ?? []).map((source) => source.id).join(', ')
              },
              {
                id: 'key',
                header: t('deliveryPage.keyClaim'),
                render: (row) => (row.keyClaim ? t('common.yes') : t('common.no'))
              }
            ]}
          />
        </Card>
        <SectionHeader title={t('deliveryPage.requirements')} />
        <Card>
          <LocalizedDataTable
            rows={state.requirements ?? []}
            getRowId={(row) => row.id ?? ''}
            density="compact"
            columns={[
              {
                id: 'title',
                header: t('deliveryPage.requirement'),
                render: (row) => row.title ?? ''
              },
              {
                id: 'priority',
                header: t('common.priority'),
                render: (row) => domainLabel(row.priority)
              },
              {
                id: 'status',
                header: t('common.status'),
                render: (row) => <StatusChip label={domainLabel(row.status)} tone={statusTone(row.status)} />
              },
              {
                id: 'actions',
                header: t('common.actions'),
                render: (row) => (
                  <Stack direction="row" wrap>
                    <Button tone="neutral" onClick={() => { if (canWriteTenant) makeReady.mutate(row.id ?? ''); }} disabled={writeDisabled || row.status !== 'Draft'}>
                      {t('deliveryPage.ready')}
                    </Button>
                    <Button tone="secondary" onClick={() => { if (canWriteTenant) createPlan.mutate(row.id ?? ''); }} disabled={writeDisabled || row.status !== 'Ready'}>
                      {t('deliveryPage.plan')}
                    </Button>
                  </Stack>
                )
              }
            ]}
          />
          <LocalizedMutationFeedback mutation={makeReady} successMessage={t('deliveryPage.requirementReady')} />
          <LocalizedMutationFeedback mutation={createPlan} successMessage={t('deliveryPage.planProposed')} />
        </Card>
        </>
        ) : null}
        {view === 'plan' ? (
        <>
        <SectionHeader title={t('deliveryPage.plan')} />
        <Card>
          <LocalizedDataTable
            rows={state.plans ?? []}
            getRowId={(plan) => plan.id ?? ''}
            density="compact"
            columns={[
              { id: 'requirement', header: t('deliveryPage.requirement'), render: plan => state.requirements?.find(item => item.id === plan.requirementId)?.title ?? plan.requirementId ?? '' },
              { id: 'tasks', header: t('common.task'), render: plan => format.number(plan.tasks?.length ?? 0) },
              { id: 'status', header: t('common.status'), render: plan => <StatusChip label={domainLabel(plan.status)} tone={statusTone(plan.status)} /> },
              { id: 'actions', header: t('common.actions'), render: plan => <Button tone="secondary" size="small" disabled={writeDisabled || plan.status !== 'Draft' || !plan.id || approvePlan.isPending} loading={approvePlan.isPending && approvePlan.variables === plan.id} onClick={() => { if (canWriteTenant && plan.id) approvePlan.mutate(plan.id); }}>{t('common.approve')}</Button> }
            ]}
          />
          <LocalizedMutationFeedback mutation={approvePlan} successMessage={t('deliveryPage.planApproved')} />
        </Card>
        <SectionHeader title={t('deliveryPage.tasksAndDefects')} />
        <Card>
          <LocalizedDataTable
            rows={state.tasks ?? []}
            getRowId={(row) => row.id ?? ''}
            density="compact"
            columns={[
              {
                id: 'title',
                header: t('common.task'),
                render: (row) => row.title ?? ''
              },
              {
                id: 'type',
                header: t('deliveryPage.type'),
                render: (row) => row.taskType ?? ''
              },
              {
                id: 'weight',
                header: t('deliveryPage.weight'),
                render: (row) => format.number(toFiniteNumber(row.weight))
              },
              {
                id: 'status',
                header: t('common.status'),
                render: (row) => <StatusChip label={domainLabel(row.status)} tone={statusTone(row.status)} />
              }
            ]}
          />
        </Card>
        <Card title={t('deliveryPage.defect')} headingLevel="h3">
          <Select label={t('deliveryPage.requirement')} value={defectRequirementId} onChange={setDefectRequirementId} options={requirementOptions} disabled={writeDisabled} />
          <FormField label={t('deliveryPage.defectTitle')}>
            <TextInput value={defectTitle} onChange={setDefectTitle} placeholder={t('deliveryPage.approvalCanBeRepeated')} disabled={writeDisabled} />
          </FormField>
          <FormField label={t('deliveryPage.reproductionSteps')}>
            <TextInput value={defectSteps} onChange={setDefectSteps} multiline minRows={2} disabled={writeDisabled} />
          </FormField>
          <Select
            label={t('common.severity')}
            value={defectSeverity}
            onChange={setDefectSeverity}
            disabled={writeDisabled}
            options={['P0', 'P1', 'P2', 'P3'].map((value) => ({
              value,
              label: domainLabel(value)
            }))}
          />
          <Button
            tone="danger"
            onClick={() => { if (canWriteTenant) reportDefect.mutate(); }}
            disabled={writeDisabled || !!defectError || reportDefect.isPending}
            loading={reportDefect.isPending}
          >
            {t('deliveryPage.reportDefect')}
          </Button>
          <LocalizedMutationFeedback mutation={reportDefect} successMessage={t('deliveryPage.defectReported')} />
          {defectError ? <Text color="error">{defectError}</Text> : null}
          <LocalizedDataTable
            rows={state.defects ?? []}
            getRowId={(row) => row.id ?? ''}
            density="compact"
            columns={[
              {
                id: 'title',
                header: t('deliveryPage.defect'),
                render: (row) => row.title ?? ''
              },
              {
                id: 'severity',
                header: t('common.severity'),
                render: (row) => <StatusChip label={domainLabel(row.severity)} tone={severityTone[row.severity ?? ''] ?? 'neutral'} />
              },
              {
                id: 'status',
                header: t('common.status'),
                render: (row) => <StatusChip label={domainLabel(row.status)} tone={statusTone(row.status)} />
              },
              {
                id: 'round',
                header: t('deliveryPage.retestRound'),
                render: (row) => format.number(toFiniteNumber(row.retestRound))
              },
              {
                id: 'actions',
                header: t('common.actions'),
                render: (row) => (
                  <Stack direction="row" wrap>
                    <Button
                      tone="secondary"
                      onClick={() => { if (canWriteTenant) setFixTarget({ id: row.id ?? '', title: row.title ?? '' }); }}
                      disabled={writeDisabled || !row.id || (row.status !== 'New' && row.status !== 'Reopened') || fixDefect.isPending}
                    >
                      {t('deliveryPage.markFixed')}
                    </Button>
                    <Button
                      tone="neutral"
                      onClick={() => { if (canWriteTenant) retest.mutate(row.id ?? ''); }}
                      disabled={writeDisabled || row.status !== 'ReadyForRetest' || Number(row.retestRound ?? 0) >= 2}
                    >
                      {t('deliveryPage.retest')}
                    </Button>
                  </Stack>
                )
              }
            ]}
          />
          {fixTarget === null ? fixDefectFeedback : null}
          <LocalizedMutationFeedback mutation={retest} successMessage={t('deliveryPage.defectRetested')} />
        </Card>
        </>
        ) : null}
        {view === 'acceptance' ? (
        <>
        <SectionHeader title={t('deliveryPage.independentAcceptance')} />
        <Card>
          <Select
            label={t('deliveryPage.requirement')}
            value={acceptanceRequirement}
            onChange={setAcceptanceRequirement}
            disabled={writeDisabled}
            options={requirementOptions}
          />

          <Stack direction="row" spacing={2} wrap>
            <Stack flex="1 1 180px">
              <FormField label={t('deliveryPage.functionalScore')}>
                <TextInput value={functionalScore} onChange={setFunctionalScore} disabled={writeDisabled} />
              </FormField>
            </Stack>
            <Stack flex="1 1 180px">
              <FormField label={t('deliveryPage.usabilityScore')}>
                <TextInput value={usabilityScore} onChange={setUsabilityScore} disabled={writeDisabled} />
              </FormField>
            </Stack>
            <Stack flex="1 1 180px">
              <FormField label={t('deliveryPage.designScore')}>
                <TextInput value={designScore} onChange={setDesignScore} disabled={writeDisabled} />
              </FormField>
            </Stack>
            <Stack flex="1 1 180px">
              <FormField label={t('deliveryPage.accessibilityScore')}>
                <TextInput value={accessibilityScore} onChange={setAccessibilityScore} disabled={writeDisabled} />
              </FormField>
            </Stack>
          </Stack>
          <Grid columns={3}>
            <FormField label={t('deliveryPage.evidenceID')}><TextInput value={acceptanceEvidenceId} onChange={setAcceptanceEvidenceId} disabled={writeDisabled} /></FormField>
            <FormField label={t('deliveryPage.evidenceKind')}><TextInput value={acceptanceEvidenceKind} onChange={setAcceptanceEvidenceKind} disabled={writeDisabled} /></FormField>
            <FormField label={t('deliveryPage.evidenceLocation')}><TextInput value={acceptanceEvidenceLocation} onChange={setAcceptanceEvidenceLocation} disabled={writeDisabled} /></FormField>
          </Grid>
          <Button onClick={submitAcceptance} disabled={writeDisabled || !!acceptanceError || acceptance.isPending} loading={acceptance.isPending}>
            {t('deliveryPage.submitAcceptanceReport')}
          </Button>
          {acceptanceError ? <Text color="error">{acceptanceError}</Text> : null}
          <LocalizedMutationFeedback mutation={acceptance} successMessage={t('deliveryPage.acceptanceReportSubmitted')} />
        </Card>
        <SectionHeader title={t('common.release')} />
        <Stack direction="row" spacing={2} wrap alignItems="stretch">
          <Stack flex="1 1 420px">
            <Card>
              <FormField label={t('common.version')}>
                <TextInput value={version} onChange={setVersion} disabled={writeDisabled} />
              </FormField>
              <FormField label={t('deliveryPage.artifactReference')}>
                <TextInput value={artifactRef} onChange={setArtifactRef} disabled={writeDisabled} />
              </FormField>
              <Button onClick={() => { if (canWriteTenant) setReleaseConfirmOpen(true); }} disabled={writeDisabled || !version || !artifactRef} loading={release.isPending}>
                {t('deliveryPage.runReleaseGate')}
              </Button>
              {releaseConfirmOpen ? null : releaseFeedback}
              {(state.releases?.length ?? 0) === 0 ? (
                <EmptyState
                  title={t('deliveryPage.noReleaseYet')}
                  description={t('deliveryPage.acceptEveryRequirementAndCloseP0P1DefectsFirst')}
                />
              ) : null}
              <Select
                label={t('deliveryPage.observeRelease')}
                value={observedReleaseId}
                onChange={setObservedReleaseId}
                disabled={writeDisabled}
                options={[
                  { value: '', label: t('deliveryPage.selectRelease') },
                  ...(state.releases ?? []).map((item) => ({
                    value: item.id ?? '',
                    label: item.version ?? ''
                  }))
                ]}
              />
              <Select
                label={t('deliveryPage.health')}
                value={releaseHealthy}
                onChange={setReleaseHealthy}
                disabled={writeDisabled}
                options={[
                  { value: 'true', label: t('deliveryPage.healthy') },
                  { value: 'false', label: t('deliveryPage.degraded') }
                ]}
              />
              <FormField label={t('deliveryPage.metricsJSON')}>
                <TextInput value={metricsJson} onChange={setMetricsJson} disabled={writeDisabled} />
              </FormField>
              <Button tone="secondary" onClick={() => { if (canWriteTenant) observe.mutate(); }} disabled={writeDisabled || !observedReleaseId} loading={observe.isPending}>
                {t('deliveryPage.recordObservation')}
              </Button>
              <LocalizedMutationFeedback mutation={observe} successMessage={t('deliveryPage.releaseObservationRecorded')} />
            </Card>
          </Stack>
          <Stack flex="1 1 420px">
            <Card title={t('deliveryPage.evidenceSummary')} headingLevel="h3">
              <LocalizedDataTable
                rows={state.releases ?? []}
                getRowId={(row) => row.id ?? ''}
                density="compact"
                columns={[
                  {
                    id: 'version',
                    header: t('common.version'),
                    render: (row) => row.version ?? ''
                  },
                  {
                    id: 'status',
                    header: t('common.status'),
                    render: (row) => <StatusChip label={domainLabel(row.status)} tone={statusTone(row.status)} />
                  },
                  {
                    id: 'artifact',
                    header: t('deliveryPage.artifact'),
                    render: (row) => row.artifactRef ?? ''
                  }
                ]}
              />
            </Card>
          </Stack>
        </Stack>
        <SectionHeader title={t('deliveryPage.terminateProject')} />
        <Card>
          <FormField label={t('deliveryPage.outcome')}>
            <TextInput value={terminationOutcome} onChange={setTerminationOutcome} disabled={writeDisabled} />
          </FormField>
          <FormField label={t('deliveryPage.whatWorked')}>
            <TextInput value={whatWorked} onChange={setWhatWorked} multiline minRows={2} disabled={writeDisabled} />
          </FormField>
          <FormField label={t('deliveryPage.whatFailed')}>
            <TextInput value={whatFailed} onChange={setWhatFailed} multiline minRows={2} disabled={writeDisabled} />
          </FormField>
          <FormField label={t('deliveryPage.lessonsOnePerLine')}>
            <TextInput value={lessons} onChange={setLessons} multiline minRows={2} disabled={writeDisabled} />
          </FormField>
          <Button
            tone="danger"
            onClick={() => { if (canWriteTenant) setTerminateConfirmOpen(true); }}
            disabled={writeDisabled || !terminationOutcome || !lessons}
            loading={terminate.isPending}
          >
            {t('deliveryPage.terminateAndSaveRetrospective')}
          </Button>
          {terminateConfirmOpen ? null : terminateFeedback}
        </Card>
        </>
        ) : null}
        <ConfirmDialog
          open={canWriteTenant && releaseConfirmOpen}
          onClose={() => setReleaseConfirmOpen(false)}
          onConfirm={() => {
            if (canWriteTenant && !release.isPending) release.mutate();
          }}
          title={t('deliveryPage.runReleaseGate')}
          description={t('deliveryPage.acceptEveryRequirementAndCloseP0P1DefectsFirst')}
          confirmLabel={t('deliveryPage.runReleaseGate')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={release.isPending}
        >
          {releaseFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={canWriteTenant && terminateConfirmOpen}
          onClose={() => setTerminateConfirmOpen(false)}
          onConfirm={() => {
            if (canWriteTenant && !terminate.isPending) terminate.mutate();
          }}
          title={t('deliveryPage.terminateProject')}
          description={t('deliveryPage.terminateAndSaveRetrospective')}
          confirmLabel={t('deliveryPage.terminateAndSaveRetrospective')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={terminate.isPending}
        >
          {terminateFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={canWriteTenant && fixTarget !== null}
          title={t('deliveryPage.markFixed')}
          description={fixTarget ? `${t('deliveryPage.defect')}: ${fixTarget.title}` : undefined}
          confirmLabel={t('deliveryPage.markFixed')}
          cancelLabel={t('common.cancel')}
          loading={fixDefect.isPending}
          onConfirm={() => {
            if (!canWriteTenant || !fixTarget || !!fixError || fixDefect.isPending) return;
            fixDefect.mutate({
              id: fixTarget.id,
              evidence: { id: fixEvidenceId.trim(), kind: fixEvidenceKind.trim(), location: fixEvidenceLocation.trim() }
            });
          }}
          onClose={() => { if (!fixDefect.isPending) setFixTarget(null); }}
        >
          <Stack spacing={2}>
            <FormField label={t('deliveryPage.evidenceID')}><TextInput value={fixEvidenceId} onChange={setFixEvidenceId} disabled={writeDisabled || fixDefect.isPending} /></FormField>
            <FormField label={t('deliveryPage.evidenceKind')}><TextInput value={fixEvidenceKind} onChange={setFixEvidenceKind} disabled={writeDisabled || fixDefect.isPending} /></FormField>
            <FormField label={t('deliveryPage.evidenceLocation')}><TextInput value={fixEvidenceLocation} onChange={setFixEvidenceLocation} disabled={writeDisabled || fixDefect.isPending} /></FormField>
            {fixError ? <Text color="error">{fixError}</Text> : null}
            {fixDefectFeedback}
          </Stack>
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
