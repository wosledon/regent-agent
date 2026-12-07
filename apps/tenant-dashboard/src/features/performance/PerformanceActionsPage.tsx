import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Box } from '@mui/material';
import { useTranslation } from 'react-i18next';
import {
  Button, Card, ConfirmDialog, ContentContainer, FormField, Grid, MetricCard,
  PageHeader, SectionHeader, Select, SemanticLink, Stack, StatusChip, Text, TextInput, type ChipTone
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { WorkspaceTabs } from '../common/WorkspaceTabs';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { useAuth } from '../../app/useAuth';
import { canAccessTenantSection } from '../../app/accessPolicy';
import { localizedGenericReasonDefaults, localizedRequiredTextError, localizedSpecificTextError } from '../../lib/localizedValidation';

function actionTone(actionType: string): ChipTone {
  return actionType === 'Terminate' ? 'error' : actionType === 'Reinstate' ? 'success' : 'info';
}

function appealTone(status: string): ChipTone {
  if (status === 'Open') return 'warning';
  if (status === 'Upheld') return 'error';
  if (status === 'Reversed') return 'success';
  return 'neutral';
}

function improvementTone(status: string): ChipTone {
  if (status === 'Approved') return 'success';
  if (status === 'Rejected') return 'error';
  return 'warning';
}

export function PerformanceActionsPage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const { session } = useAuth();
  const { access, canWriteTenant, canReadEmployees, canDecideApproval, runWrite } = useTenantPermissions();
  const queryClient = useQueryClient();
  const actions = useQuery({ queryKey: ['performance-actions'], queryFn: api.performanceActions });
  const improvements = useQuery({ queryKey: ['improvements'], queryFn: api.improvements });
  const employees = useQuery({ queryKey: ['employees'], queryFn: api.employees, enabled: canReadEmployees });
  const [actionEmployeeId, setActionEmployeeId] = useState('');
  const [actionType, setActionType] = useState('Coaching');
  const [reason, setReason] = useState('');
  const [approvalId, setApprovalId] = useState('');
  const [actionConfirmOpen, setActionConfirmOpen] = useState(false);
  const [improvementEmployeeId, setImprovementEmployeeId] = useState('');
  const [category, setCategory] = useState('process');
  const [summary, setSummary] = useState('');
  const [benefit, setBenefit] = useState('');
  const [appealTarget, setAppealTarget] = useState<{ id: string; employeeId: string } | null>(null);
  const [appealReason, setAppealReason] = useState('');
  const [appealResolutionTarget, setAppealResolutionTarget] = useState<{ id: string; employeeId: string; upheld: boolean } | null>(null);
  const [appealReviewer, setAppealReviewer] = useState(session?.displayName ?? session?.email ?? '');
  const [appealResolution, setAppealResolution] = useState('');
  const [improvementReview, setImprovementReview] = useState<{ id: string; employeeId: string; approved: boolean } | null>(null);
  const [improvementReviewer, setImprovementReviewer] = useState(session?.displayName ?? session?.email ?? '');
  const [improvementNote, setImprovementNote] = useState('');
  const approvalActionType = actionType === 'Terminate' ? 'employee.terminate' : actionType;
  const canPerformAction = canDecideApproval(approvalActionType);
  const approvalRequiredMessage = t('performancePage.approvalAuthorityRequired');
  const runApprovalAction = <T,>(action: () => T): T => {
    if (!canPerformAction) throw new Error(approvalRequiredMessage);
    return action();
  };
  const invalidate = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: ['performance-actions'] }),
    queryClient.invalidateQueries({ queryKey: ['improvements'] })
  ]);
  const perform = useMutation({
    mutationFn: () => runApprovalAction(() => api.performAction(actionEmployeeId, actionType, reason.trim(), approvalId.trim() || undefined)),
    onSuccess: async () => { setReason(''); setApprovalId(''); setActionConfirmOpen(false); await invalidate(); }
  });
  const propose = useMutation({
    mutationFn: () => runWrite(() => api.proposeImprovement(improvementEmployeeId, category, summary.trim(), benefit.trim())),
    onSuccess: async () => { setSummary(''); setBenefit(''); await invalidate(); }
  });
  const appeal = useMutation({
    mutationFn: ({ id, reason: appealReason }: { id: string; reason: string }) => runWrite(() => api.appealPerformanceAction(id, appealReason)),
    onSuccess: async () => { setAppealTarget(null); setAppealReason(''); await invalidate(); }
  });
  const resolveAppeal = useMutation({
    mutationFn: ({ id, upheld }: { id: string; upheld: boolean }) => runWrite(() => api.resolvePerformanceAppeal(id, upheld, appealReviewer.trim(), appealResolution.trim())),
    onSuccess: async () => { setAppealResolutionTarget(null); setAppealResolution(''); await invalidate(); }
  });
  const reviewImprovement = useMutation({
    mutationFn: ({ id, approved }: { id: string; approved: boolean }) => runWrite(() => api.reviewImprovement(id, approved, improvementReviewer.trim(), improvementNote.trim())),
    onSuccess: async () => { setImprovementReview(null); setImprovementNote(''); await invalidate(); }
  });
  const performFeedback = <LocalizedMutationFeedback mutation={perform} successMessage={t('performancePage.performanceActionRecorded')} />;
  const appealFeedback = <LocalizedMutationFeedback mutation={appeal} successMessage={t('performancePage.performanceAppealOpened')} />;
  const resolveAppealFeedback = <LocalizedMutationFeedback mutation={resolveAppeal} successMessage={t('performancePage.performanceAppealResolved')} />;
  const reviewImprovementFeedback = <LocalizedMutationFeedback mutation={reviewImprovement} successMessage={t('performancePage.improvementReviewed')} />;

  if (actions.isLoading || improvements.isLoading) return <LocalizedLoadingState />;
  const error = actions.error ?? improvements.error;
  if (error) return <LocalizedErrorState error={error} />;

  const actionRows = actions.data ?? [];
  const improvementRows = improvements.data ?? [];
  const employeeRows = canReadEmployees ? employees.data ?? [] : [];
  const employeeFormDisabled = !canReadEmployees || employees.isLoading || Boolean(employees.error);
  const actionFormDisabled = employeeFormDisabled;
  const improvementFormDisabled = employeeFormDisabled || !canWriteTenant;
  const employeeOptions = [{ value: '', label: t('evaluationsPage.selectEmployee') }, ...employeeRows.map(employee => ({ value: employee.id, label: `${employee.displayName} · ${employee.employeeNo}` }))];
  const openAppeals = actionRows.filter(row => row.appealStatus === 'Open').length;
  const pendingImprovements = improvementRows.filter(row => row.status === 'Proposed').length;
  const validActionEmployee = !employeeFormDisabled && employeeRows.some(employee => employee.id === actionEmployeeId);
  const validImprovementEmployee = !employeeFormDisabled && employeeRows.some(employee => employee.id === improvementEmployeeId);
  const executeDisabled = !canPerformAction || !validActionEmployee || !reason.trim() || (actionType === 'Terminate' && !approvalId.trim()) || perform.isPending;
  const appealError = localizedSpecificTextError(appealReason, t('common.reason'), localizedGenericReasonDefaults(t), t);
  const resolutionError = localizedRequiredTextError(appealReviewer, t('memoryPage.reviewer'), t)
    ?? localizedSpecificTextError(appealResolution, t('recruitmentPage.appealResolution'), localizedGenericReasonDefaults(t), t);
  const improvementReviewError = localizedRequiredTextError(improvementReviewer, t('memoryPage.reviewer'), t)
    ?? localizedSpecificTextError(improvementNote, t('common.reason'), localizedGenericReasonDefaults(t), t);

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('performancePage.actionsAndAppeals')}
          description={t('performancePage.aIAssistedNonTerminationActionsHumanApprovedTerminationAndAppeals')}
          meta={<><StatusChip label={t('common.status')} tone="info" /><StatusChip label={t('common.evidence')} tone="neutral" /></>}
        />
        <WorkspaceTabs
          value="actions"
          ariaLabel={t('performancePage.pageTabs')}
          items={[
            { value: 'overview', label: t('performancePage.overview'), path: '/performance' },
            ...(canAccessTenantSection(access, 'performanceActions') ? [{ value: 'actions', label: t('performancePage.actionsAndAppeals'), path: '/performance/actions' }] : [])
          ]}
        />
        <Grid columns={3}>
          <MetricCard label={t('performancePage.actionsAndAppeals')} value={format.number(actionRows.length)} hint={t('performancePage.performAction')} icon="performance" />
          <MetricCard label={t('common.appeal')} value={format.number(openAppeals)} hint={t('performancePage.performanceAppealOpened')} icon="approval" tone={openAppeals > 0 ? 'warning' : 'default'} />
          <MetricCard label={t('performancePage.employeeImprovementProposal')} value={format.number(pendingImprovements)} hint={t('performancePage.submitProposal')} icon="workflow" tone={pendingImprovements > 0 ? 'info' : 'default'} />
        </Grid>
        {!canReadEmployees ? <LocalizedReadOnlyNotice description={t('access.employeesReadRequired')} /> : null}
        {!canPerformAction ? <LocalizedReadOnlyNotice description={t('performancePage.approvalAuthorityRequired')} /> : null}
        {!canWriteTenant ? <LocalizedReadOnlyNotice description={t('performancePage.tenantWriteRequired')} /> : null}
        {canReadEmployees && employees.error ? <LocalizedErrorState error={employees.error} onRetry={() => void employees.refetch()} /> : null}
        <Grid columns={2}>
          <Card title={t('performancePage.performAction')} description={t('performancePage.aIAssistedNonTerminationActionsHumanApprovedTerminationAndAppeals')} headingLevel="h2" padding="small" action={<StatusChip label={domainLabel(actionType)} tone={actionTone(actionType)} />}>
            <Box component="fieldset" disabled={actionFormDisabled} sx={{ border: 0, m: 0, p: 0, minWidth: 0 }}>
              <Grid columns={2}>
                <Select label={t('common.employeeID')} value={actionEmployeeId} onChange={setActionEmployeeId} disabled={actionFormDisabled || perform.isPending} options={employeeOptions} searchable />
                <Select label={t('common.action')} value={actionType} onChange={setActionType} disabled={actionFormDisabled || perform.isPending} options={['Coaching', 'Transfer', 'Demotion', 'Freeze', 'Terminate', 'Reinstate'].map(value => ({ value, label: domainLabel(value) }))} />
              </Grid>
              <FormField label={t('common.reason')} required><TextInput value={reason} onChange={setReason} multiline minRows={3} disabled={perform.isPending} /></FormField>
              {actionType === 'Terminate' ? <FormField label={t('performancePage.bossApprovalID')} required><TextInput value={approvalId} onChange={setApprovalId} disabled={perform.isPending} /></FormField> : null}
              <Stack direction="row" spacing={1.5} alignItems="center" wrap>
                <Button tone={actionType === 'Terminate' ? 'danger' : 'primary'} onClick={() => { if (canPerformAction) setActionConfirmOpen(true); }} disabled={executeDisabled} loading={perform.isPending}>{t('performancePage.executeAction')}</Button>
                {actionConfirmOpen ? null : performFeedback}
              </Stack>
            </Box>
          </Card>
          <Card title={t('performancePage.employeeImprovementProposal')} headingLevel="h2" padding="small" action={<StatusChip label={domainLabel(category)} tone="info" />}>
            <Box component="fieldset" disabled={improvementFormDisabled} sx={{ border: 0, m: 0, p: 0, minWidth: 0 }}>
              <Grid columns={2}>
                <Select label={t('common.employeeID')} value={improvementEmployeeId} onChange={setImprovementEmployeeId} disabled={improvementFormDisabled || propose.isPending} options={employeeOptions} searchable />
                <Select label={t('common.category')} value={category} onChange={setCategory} disabled={improvementFormDisabled || propose.isPending} options={['process', 'skill', 'tool', 'model', 'organization'].map(value => ({ value, label: domainLabel(value) }))} />
              </Grid>
              <FormField label={t('common.summary')} required><TextInput value={summary} onChange={setSummary} multiline minRows={3} disabled={propose.isPending} /></FormField>
              <FormField label={t('performancePage.expectedBenefit')} required><TextInput value={benefit} onChange={setBenefit} disabled={propose.isPending} /></FormField>
              <Stack direction="row" spacing={1.5} alignItems="center" wrap>
                <Button tone="secondary" onClick={() => { if (canWriteTenant) propose.mutate(); }} disabled={!canWriteTenant || !validImprovementEmployee || !summary.trim() || !benefit.trim() || propose.isPending} loading={propose.isPending}>{t('performancePage.submitProposal')}</Button>
                <LocalizedMutationFeedback mutation={propose} successMessage={t('performancePage.improvementProposed')} />
              </Stack>
            </Box>
          </Card>
        </Grid>
        <SectionHeader title={t('performancePage.actionsAndAppeals')} action={<StatusChip label={format.number(actionRows.length)} tone="neutral" />} />
        <Card padding="none">
          <LocalizedDataTable
            rows={actionRows}
            getRowId={row => row.id}
            density="compact"
            minWidth={1120}
            ariaLabel={t('performancePage.actionsAndAppeals')}
            columns={[
              { id: 'employee', header: t('performancePage.employee'), render: row => <SemanticLink href={`/organization/employees/${row.employeeId}`}><Text variant="bodyStrong">{row.employeeId}</Text></SemanticLink> },
              { id: 'action', header: t('common.action'), render: row => <StatusChip label={domainLabel(row.actionType)} tone={actionTone(row.actionType)} /> },
              { id: 'reason', header: t('common.reason'), render: row => <Text sx={{ minWidth: 220, whiteSpace: 'pre-wrap' }}>{row.reason}</Text> },
              { id: 'approval', header: t('performancePage.bossApprovalID'), render: row => row.approvalId ? <Text variant="mono">{row.approvalId}</Text> : t('common.notAvailable') },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Completed' ? 'success' : 'info'} /> },
              { id: 'appeal', header: t('common.appeal'), render: row => <StatusChip label={domainLabel(row.appealStatus)} tone={appealTone(row.appealStatus)} /> },
              { id: 'actions', header: t('common.actions'), render: row => <Stack direction="row" spacing={1} wrap>
                <Button size="small" tone="neutral" onClick={() => { if (canWriteTenant) { setAppealTarget({ id: row.id, employeeId: row.employeeId }); setAppealReason(''); } }} disabled={!canWriteTenant || (row.appealStatus !== 'None' && row.appealStatus !== 'Rejected') || appeal.isPending}>{t('common.appeal')}</Button>
                {row.appealStatus === 'Open' ? <Button size="small" tone="secondary" onClick={() => { if (canWriteTenant) { setAppealResolutionTarget({ id: row.id, employeeId: row.employeeId, upheld: true }); setAppealResolution(''); } }} disabled={!canWriteTenant || resolveAppeal.isPending}>{t('performancePage.uphold')}</Button> : null}
                {row.appealStatus === 'Open' ? <Button size="small" tone="danger" onClick={() => { if (canWriteTenant) { setAppealResolutionTarget({ id: row.id, employeeId: row.employeeId, upheld: false }); setAppealResolution(''); } }} disabled={!canWriteTenant || resolveAppeal.isPending}>{t('performancePage.reverse')}</Button> : null}
              </Stack> }
            ]}
          />
        </Card>
        {appealTarget === null ? appealFeedback : null}
        {appealResolutionTarget === null ? resolveAppealFeedback : null}
        <SectionHeader title={t('performancePage.employeeImprovementProposal')} action={<StatusChip label={format.number(pendingImprovements)} tone="warning" />} />
        <Card padding="none">
          <LocalizedDataTable
            rows={improvementRows}
            getRowId={row => row.id}
            density="compact"
            minWidth={1040}
            ariaLabel={t('performancePage.employeeImprovementProposal')}
            columns={[
              { id: 'employee', header: t('performancePage.employee'), render: row => <SemanticLink href={`/organization/employees/${row.employeeId}`}><Text variant="bodyStrong">{row.employeeId}</Text></SemanticLink> },
              { id: 'category', header: t('common.category'), render: row => domainLabel(row.category) },
              { id: 'summary', header: t('common.summary'), render: row => <Text sx={{ minWidth: 240, whiteSpace: 'pre-wrap' }}>{row.summary}</Text> },
              { id: 'benefit', header: t('performancePage.expectedBenefit'), render: row => <Text sx={{ minWidth: 200, whiteSpace: 'pre-wrap' }}>{row.expectedBenefit}</Text> },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={improvementTone(row.status)} /> },
              { id: 'actions', header: t('common.actions'), render: row => row.status === 'Proposed' ? <Stack direction="row" spacing={1}>
                <Button size="small" tone="secondary" disabled={!canWriteTenant || reviewImprovement.isPending} onClick={() => { if (canWriteTenant) { setImprovementReview({ id: row.id, employeeId: row.employeeId, approved: true }); setImprovementNote(''); } }}>{t('common.approve')}</Button>
                <Button size="small" tone="danger" disabled={!canWriteTenant || reviewImprovement.isPending} onClick={() => { if (canWriteTenant) { setImprovementReview({ id: row.id, employeeId: row.employeeId, approved: false }); setImprovementNote(''); } }}>{t('common.reject')}</Button>
              </Stack> : t('common.notAvailable') }
            ]}
          />
        </Card>
        {improvementReview === null ? reviewImprovementFeedback : null}
        <ConfirmDialog
          open={actionConfirmOpen && canPerformAction}
          title={t('performancePage.executeAction')}
          description={actionType === 'Terminate' ? <Text component="span" sx={{ whiteSpace: 'pre-line' }}>{t('performancePage.confirmTerminate', { employeeId: actionEmployeeId, approvalId, reason: reason.trim() })}</Text> : `${domainLabel(actionType)} · ${actionEmployeeId}\n${reason.trim()}`}
          confirmLabel={t('performancePage.executeAction')}
          cancelLabel={t('common.cancel')}
          tone={actionType === 'Terminate' || actionType === 'Demotion' ? 'danger' : 'primary'}
          loading={perform.isPending}
          requireText={actionEmployeeId}
          requireTextLabel={t('common.typeToConfirm', { value: actionEmployeeId })}
          onConfirm={() => { if (canPerformAction && !perform.isPending) perform.mutate(); }}
          onClose={() => { if (!perform.isPending) setActionConfirmOpen(false); }}
        >
          {performFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={appealTarget !== null && canWriteTenant}
          title={t('common.appeal')}
          description={appealTarget?.employeeId}
          confirmLabel={t('common.appeal')}
          cancelLabel={t('common.cancel')}
          loading={appeal.isPending}
          onConfirm={() => { if (canWriteTenant && appealTarget && !appealError && !appeal.isPending) appeal.mutate({ id: appealTarget.id, reason: appealReason.trim() }); }}
          onClose={() => { if (!appeal.isPending) setAppealTarget(null); }}
        >
          <Stack spacing={2}>
            <FormField label={t('common.reason')} error={appealError ?? undefined}><TextInput value={appealReason} onChange={setAppealReason} multiline minRows={3} disabled={!canWriteTenant || appeal.isPending} /></FormField>
            {appealError ? <Text color="error">{appealError}</Text> : null}
            {appealFeedback}
          </Stack>
        </ConfirmDialog>
        <ConfirmDialog
          open={appealResolutionTarget !== null && canWriteTenant}
          title={t('recruitmentPage.appealResolution')}
          description={appealResolutionTarget?.employeeId}
          confirmLabel={t('recruitmentPage.resolveAppeal')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={resolveAppeal.isPending}
          onConfirm={() => { if (canWriteTenant && appealResolutionTarget && !resolutionError && !resolveAppeal.isPending) resolveAppeal.mutate({ id: appealResolutionTarget.id, upheld: appealResolutionTarget.upheld }); }}
          onClose={() => { if (!resolveAppeal.isPending) setAppealResolutionTarget(null); }}
        >
          <Stack spacing={2}>
            <FormField label={t('memoryPage.reviewer')}><TextInput value={appealReviewer} onChange={setAppealReviewer} disabled={!canWriteTenant || resolveAppeal.isPending} /></FormField>
            <FormField label={t('recruitmentPage.appealResolution')} error={resolutionError ?? undefined}><TextInput value={appealResolution} onChange={setAppealResolution} multiline minRows={3} disabled={!canWriteTenant || resolveAppeal.isPending} /></FormField>
            {resolutionError ? <Text color="error">{resolutionError}</Text> : null}
            {resolveAppealFeedback}
          </Stack>
        </ConfirmDialog>
        <ConfirmDialog
          open={improvementReview !== null && canWriteTenant}
          title={improvementReview?.approved ? t('common.approve') : t('common.reject')}
          description={improvementReview?.employeeId}
          confirmLabel={improvementReview?.approved ? t('common.approve') : t('common.reject')}
          cancelLabel={t('common.cancel')}
          tone={improvementReview?.approved ? 'primary' : 'danger'}
          loading={reviewImprovement.isPending}
          onConfirm={() => { if (canWriteTenant && improvementReview && !improvementReviewError && !reviewImprovement.isPending) reviewImprovement.mutate({ id: improvementReview.id, approved: improvementReview.approved }); }}
          onClose={() => { if (!reviewImprovement.isPending) setImprovementReview(null); }}
        >
          <Stack spacing={2}>
            <FormField label={t('memoryPage.reviewer')}><TextInput value={improvementReviewer} onChange={setImprovementReviewer} disabled={!canWriteTenant || reviewImprovement.isPending} /></FormField>
            <FormField label={t('common.reason')} error={improvementReviewError ?? undefined}><TextInput value={improvementNote} onChange={setImprovementNote} multiline minRows={2} disabled={!canWriteTenant || reviewImprovement.isPending} /></FormField>
            {improvementReviewError ? <Text color="error">{improvementReviewError}</Text> : null}
            {reviewImprovementFeedback}
          </Stack>
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
