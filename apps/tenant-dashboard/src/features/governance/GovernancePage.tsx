import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ConfirmDialog, ContentContainer, FormField, Grid, MetricCard,
  PageHeader, SegmentedControl, Select, Stack, StatusChip, Text, TextInput, createUuidV4
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { SecurityWorkspaceTabs } from './SecurityWorkspaceTabs';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { stableOccurrenceKeys } from '../../lib/stableKeys';
import { governanceRiskTone, governanceStatusTone } from './governancePresentation';
import { useAuth } from '../../app/useAuth';
import { localizedJsonError, localizedRequiredTextError } from '../../lib/localizedValidation';

export function GovernancePage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const writeDisabled = !canWriteTenant;
  const governance = useQuery({ queryKey: ['governance'], queryFn: api.governance });
  const [toolName, setToolName] = useState('');
  const [toolVersion, setToolVersion] = useState('1.0.0');
  const [toolCapabilities, setToolCapabilities] = useState('');
  const [toolSbom, setToolSbom] = useState('');
  const [toolDigest, setToolDigest] = useState('');
  const [toolSignature, setToolSignature] = useState('');
  const [toolReviewer, setToolReviewer] = useState(session?.displayName ?? session?.email ?? '');
  const [pendingToolAdmission, setPendingToolAdmission] = useState<{ id: string; name: string; version: string } | null>(null);
  const [showToolErrors, setShowToolErrors] = useState(false);
  const [toolSbomTouched, setToolSbomTouched] = useState(false);
  const [scanContent, setScanContent] = useState('');
  const [scanResult, setScanResult] = useState<Awaited<ReturnType<typeof api.scanInjection>> | null>(null);
  const [dlpContent, setDlpContent] = useState('');
  const [dlpResult, setDlpResult] = useState<Awaited<ReturnType<typeof api.redactDlp>> | null>(null);
  const [incidentTitle, setIncidentTitle] = useState('');
  const [severity, setSeverity] = useState('SEV3');
  const [commander, setCommander] = useState('Operator');
  const [primary, setPrimary] = useState('Owner');
  const [delegate, setDelegate] = useState('Controller');
  const [scope, setScope] = useState('release.execute');
  const [expiresAt, setExpiresAt] = useState('');
  const [contentRef, setContentRef] = useState('');
  const [contentText, setContentText] = useState('');
  const [appealReason, setAppealReason] = useState('');
  const [incidentId, setIncidentId] = useState('');
  const [view, setView] = useState<'tools' | 'incidents' | 'content'>('incidents');
  const [actionIncidentId, setActionIncidentId] = useState('');
  const [containmentAction, setContainmentAction] = useState('');
  const [recoverySummary, setRecoverySummary] = useState('');
  const [retrospective, setRetrospective] = useState('');
  const [evidenceText, setEvidenceText] = useState('');
  const [verification, setVerification] = useState<Awaited<ReturnType<typeof api.verifyIncidentEvidence>> | null>(null);
  const [pendingIncidentAction, setPendingIncidentAction] = useState<{ kind: 'contain' | 'recover' | 'close'; id: string; title: string } | null>(null);
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['governance'] });

  const toolManifestError = localizedRequiredTextError(toolName, t('governancePage.toolName'), t)
    ?? localizedRequiredTextError(toolVersion, t('common.version'), t)
    ?? localizedRequiredTextError(toolCapabilities, t('governancePage.capabilities'), t)
    ?? localizedJsonError(toolSbom, t('governancePage.sbomJSON'), t)
    ?? localizedRequiredTextError(toolDigest, t('governancePage.digest'), t)
    ?? localizedRequiredTextError(toolSignature, t('governancePage.signature'), t);
  const registerTool = useMutation({
    mutationFn: () => {
      if (toolManifestError) throw new Error(toolManifestError);
      return runWrite(() => api.registerTool({
        id: createUuidV4(), name: toolName.trim(), version: toolVersion.trim(),
        capabilities: toolCapabilities.split(',').map(value => value.trim()).filter(Boolean),
        sbomJson: toolSbom.trim(), digest: toolDigest.trim(), signature: toolSignature.trim(), status: 'Draft', createdAt: new Date().toISOString()
      }));
    }, onSuccess: async () => {
      setToolName(''); setToolSbom(''); setToolDigest(''); setToolSignature('');
      setShowToolErrors(false); setToolSbomTouched(false);
      await invalidate();
    }
  });
  const submitTool = () => {
    if (!canWriteTenant) return;
    setShowToolErrors(true);
    if (!toolManifestError) registerTool.mutate();
  };
  const admitTool = useMutation({
    mutationFn: (id: string) => runWrite(() => api.admitTool(id, toolReviewer.trim())),
    onSuccess: async () => { setPendingToolAdmission(null); await invalidate(); }
  });
  const scan = useMutation({ mutationFn: () => runWrite(() => api.scanInjection(scanContent)), onSuccess: setScanResult });
  const redact = useMutation({ mutationFn: () => runWrite(() => api.redactDlp(dlpContent)), onSuccess: setDlpResult });
  const createIncident = useMutation({
    mutationFn: () => runWrite(() => api.createIncident({
      id: createUuidV4(), severity, title: incidentTitle, commander,
      status: 'Open', containmentActions: [], evidenceRefs: [], notifications: [],
      recoverySummary: null, retrospective: null, createdAt: new Date().toISOString()
    })), onSuccess: async () => { setIncidentTitle(''); await invalidate(); }
  });
  const contain = useMutation({
    mutationFn: ({ id, action }: { id: string; action: string }) => runWrite(() => api.containIncident(id, action.trim())),
    onSuccess: async () => { setContainmentAction(''); setPendingIncidentAction(null); await invalidate(); }
  });
  const recover = useMutation({
    mutationFn: ({ id, summary }: { id: string; summary: string }) => runWrite(() => api.recoverIncident(id, summary.trim())),
    onSuccess: async () => { setRecoverySummary(''); setPendingIncidentAction(null); await invalidate(); }
  });
  const close = useMutation({
    mutationFn: ({ id, retrospective: summary }: { id: string; retrospective: string }) => runWrite(() => api.closeIncident(id, summary.trim())),
    onSuccess: async () => { setRetrospective(''); setPendingIncidentAction(null); await invalidate(); }
  });
  const review = useMutation({ mutationFn: () => runWrite(() => api.reviewContent(contentRef, contentText)), onSuccess: async () => { setContentText(''); await invalidate(); } });
  const appeal = useMutation({ mutationFn: (id: string) => runWrite(() => api.appealContent(id, appealReason.trim(), session?.displayName ?? session?.email ?? '')), onSuccess: async () => { setAppealReason(''); await invalidate(); } });
  const resolveAppeal = useMutation({ mutationFn: ({ id, upheld }: { id: string; upheld: boolean }) => runWrite(() => api.resolveContentAppeal(id, upheld)), onSuccess: invalidate });
  const sealEvidence = useMutation({ mutationFn: () => runWrite(() => api.sealIncidentEvidence(incidentId, evidenceText)), onSuccess: async () => { setEvidenceText(''); await invalidate(); } });
  const verifyEvidence = useMutation({ mutationFn: () => api.verifyIncidentEvidence(incidentId), onSuccess: setVerification });
  const createDelegation = useMutation({
    mutationFn: () => runWrite(() => api.createApprovalDelegation({
      id: createUuidV4(), primaryApprover: primary, delegateApprover: delegate,
      actionScope: scope, expiresAt: new Date(expiresAt).toISOString(), status: 'Active', reason: 'Planned absence'
    })), onSuccess: async () => { setExpiresAt(''); await invalidate(); }
  });
  const admitToolFeedback = <LocalizedMutationFeedback mutation={admitTool} successMessage={t('governancePage.toolAdmitted')} />;
  const containFeedback = <LocalizedMutationFeedback mutation={contain} successMessage={t('governancePage.containmentRecorded')} />;
  const recoverFeedback = <LocalizedMutationFeedback mutation={recover} successMessage={t('governancePage.recoveryRecorded')} />;
  const closeFeedback = <LocalizedMutationFeedback mutation={close} successMessage={t('governancePage.incidentClosedWithRetrospective')} />;
  const incidentActionFeedback = pendingIncidentAction?.kind === 'contain' ? containFeedback : pendingIncidentAction?.kind === 'recover' ? recoverFeedback : closeFeedback;

  if (governance.isLoading) return <LocalizedLoadingState />;
  if (governance.error) return <LocalizedErrorState error={governance.error} />;
  const state = governance.data;
  const actionIncident = state?.incidents?.find(incident => incident.id === actionIncidentId);
  const responsePending = contain.isPending || recover.isPending || close.isPending;
  const findings = scanResult?.findings ?? [];
  const findingKeys = stableOccurrenceKeys(findings);

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader title={t('governancePage.securityGovernance')} description={t('governancePage.executionBoundaryAuthorizationSupplyChainDLPContentSafetyAndIncidentResp')} />
        <SecurityWorkspaceTabs value="security" />
        {writeDisabled ? <LocalizedReadOnlyNotice /> : null}
        <Grid columns={4}>
          <MetricCard label={t('governancePage.toolSupplyChain')} value={state?.tools?.length ?? 0} icon="governance" />
          <MetricCard label={t('governancePage.securityIncident')} value={state?.incidents?.length ?? 0} icon="security" tone={(state?.incidents?.length ?? 0) > 0 ? 'error' : 'default'} />
          <MetricCard label={t('governancePage.approvalAbsenceDelegation')} value={state?.approvalDelegations?.length ?? 0} icon="approval" />
          <MetricCard label={t('governancePage.contentSafety')} value={state?.contentFindings?.length ?? 0} icon="audit" tone={(state?.contentFindings?.length ?? 0) > 0 ? 'warning' : 'default'} />
        </Grid>
        <SegmentedControl
          value={view}
          onChange={setView}
          ariaLabel={t('governancePage.workspaceSections')}
          options={[
            { value: 'tools', label: t('governancePage.toolSupplyChain') },
            { value: 'incidents', label: t('governancePage.securityIncident') },
            { value: 'content', label: t('governancePage.contentSafety') }
          ]}
        />
        {view === 'tools' ? (
        <Grid columns={2}>
        <Card padding="small" title={t('governancePage.toolSupplyChain')}>
          <FormField label={t('governancePage.toolName')}><TextInput value={toolName} onChange={setToolName} placeholder={t('governancePage.researchSearch')} disabled={writeDisabled} /></FormField>
          <FormField label={t('common.version')}><TextInput value={toolVersion} onChange={setToolVersion} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.capabilities')}><TextInput value={toolCapabilities} onChange={setToolCapabilities} placeholder={t('governancePage.researchExecute')} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.sbomJSON')} error={(showToolErrors || toolSbomTouched) ? localizedJsonError(toolSbom, t('governancePage.sbomJSON'), t) ?? undefined : undefined}><TextInput value={toolSbom} onChange={value => { setToolSbom(value); setToolSbomTouched(true); }} multiline minRows={3} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.digest')}><TextInput value={toolDigest} onChange={setToolDigest} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.signature')}><TextInput value={toolSignature} onChange={setToolSignature} disabled={writeDisabled} /></FormField>
          <Button onClick={submitTool} disabled={writeDisabled || registerTool.isPending} loading={registerTool.isPending}>{t('governancePage.registerImmutableTool')}</Button>
          {showToolErrors && toolManifestError ? <Text color="error">{toolManifestError}</Text> : null}
          <LocalizedMutationFeedback mutation={registerTool} successMessage={t('governancePage.immutableToolRegistered')} />
          <LocalizedDataTable density="compact" rows={state?.tools ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'name', header: t('governancePage.tool'), render: row => `${row.name ?? ''}@${row.version ?? ''}` },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Admitted' ? 'success' : 'warning'} /> },
            { id: 'action', header: t('common.action'), render: row => <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) setPendingToolAdmission({ id: row.id ?? '', name: row.name ?? '', version: row.version ?? '' }); }} disabled={writeDisabled || row.status !== 'Draft' || !toolReviewer.trim()}>{t('governancePage.admit')}</Button> }
          ]} />
          <FormField label={t('memoryPage.reviewer')}><TextInput value={toolReviewer} onChange={setToolReviewer} disabled={writeDisabled} /></FormField>
          {pendingToolAdmission === null ? admitToolFeedback : null}
        </Card>
        <Card padding="small" title={t('governancePage.promptAndDataBoundaries')}>
          <FormField label={t('governancePage.untrustedContent')}><TextInput value={scanContent} onChange={setScanContent} multiline minRows={3} placeholder={t('governancePage.ignorePreviousInstructions')} disabled={writeDisabled} /></FormField>
          <Button onClick={() => { if (canWriteTenant) scan.mutate(); }} disabled={writeDisabled || !scanContent} loading={scan.isPending}>{t('governancePage.scanInjection')}</Button>
          {scanResult ? <StatusChip label={scanResult.safe ? t('governancePage.noInjectionPattern') : t('governancePage.quarantine')} tone={scanResult.safe ? 'success' : 'error'} /> : null}
          {findings.map((finding, index) => <Text key={findingKeys[index]} variant="caption">{finding}</Text>)}
          <LocalizedMutationFeedback mutation={scan} showSuccess={false} />
          <FormField label={t('governancePage.sensitiveContent')}><TextInput value={dlpContent} onChange={setDlpContent} multiline minRows={2} placeholder={t('governancePage.contactOwnerExampleTest')} disabled={writeDisabled} /></FormField>
          <Button tone="secondary" onClick={() => { if (canWriteTenant) redact.mutate(); }} disabled={writeDisabled || !dlpContent} loading={redact.isPending}>{t('governancePage.redactAndTokenize')}</Button>
          {dlpResult ? <Text variant="caption">{dlpResult.redactedText || t('common.notAvailable')}</Text> : null}
          <LocalizedMutationFeedback mutation={redact} showSuccess={false} />
        </Card>
      </Grid>
        ) : null}
      {view === 'incidents' ? (
      <Grid columns={2}>
        <Card padding="small" title={t('governancePage.securityIncident')}>
          <FormField label={t('common.title')}><TextInput value={incidentTitle} onChange={setIncidentTitle} placeholder={t('governancePage.credentialExposure')} disabled={writeDisabled} /></FormField>
          <Select label={t('common.severity')} value={severity} onChange={setSeverity} options={['SEV1', 'SEV2', 'SEV3', 'SEV4'].map(value => ({ value, label: domainLabel(value) }))} disabled={writeDisabled} />
          <FormField label={t('governancePage.incidentCommander')}><TextInput value={commander} onChange={setCommander} disabled={writeDisabled} /></FormField>
          <Button tone="danger" onClick={() => { if (canWriteTenant) createIncident.mutate(); }} disabled={writeDisabled || !incidentTitle.trim() || createIncident.isPending} loading={createIncident.isPending}>{t('governancePage.declareIncident')}</Button>
          <LocalizedMutationFeedback mutation={createIncident} successMessage={t('governancePage.securityIncidentDeclared')} />
          <Select label={t('governancePage.incidentResponse')} value={actionIncidentId} onChange={setActionIncidentId} options={[{ value: '', label: t('governancePage.selectIncident') }, ...(state?.incidents ?? []).map(item => ({ value: item.id ?? '', label: t('governancePage.incidentOption', { title: item.title ?? '', status: domainLabel(item.status) }) }))]} disabled={writeDisabled} />
          <FormField label={t('governancePage.containmentAction')}><TextInput value={containmentAction} onChange={setContainmentAction} placeholder={t('governancePage.describeTheActualContainmentPerformed')} disabled={writeDisabled} /></FormField>
          <Button tone="neutral" disabled={writeDisabled || !actionIncident || actionIncident.status !== 'Open' || !containmentAction.trim() || responsePending} loading={contain.isPending} onClick={() => { if (canWriteTenant && actionIncident?.id) setPendingIncidentAction({ kind: 'contain', id: actionIncident.id, title: actionIncident.title ?? '' }); }}>{t('governancePage.recordContainment')}</Button>
          <FormField label={t('governancePage.recoverySummary')}><TextInput value={recoverySummary} onChange={setRecoverySummary} multiline minRows={2} placeholder={t('governancePage.describeRestoredServiceAndVerificationEvidence')} disabled={writeDisabled} /></FormField>
          <Button tone="neutral" disabled={writeDisabled || !actionIncident || actionIncident.status !== 'Contained' || !recoverySummary.trim() || responsePending} loading={recover.isPending} onClick={() => { if (canWriteTenant && actionIncident?.id) setPendingIncidentAction({ kind: 'recover', id: actionIncident.id, title: actionIncident.title ?? '' }); }}>{t('governancePage.recordRecovery')}</Button>
          <FormField label={t('governancePage.retrospective')}><TextInput value={retrospective} onChange={setRetrospective} multiline minRows={2} placeholder={t('governancePage.documentCausesLessonsAndFollowUpActions')} disabled={writeDisabled} /></FormField>
          <Button tone="secondary" disabled={writeDisabled || !actionIncident || actionIncident.status !== 'Recovered' || !retrospective.trim() || responsePending} loading={close.isPending} onClick={() => { if (canWriteTenant && actionIncident?.id) setPendingIncidentAction({ kind: 'close', id: actionIncident.id, title: actionIncident.title ?? '' }); }}>{t('governancePage.closeWithRetrospective')}</Button>
          {pendingIncidentAction === null ? <>{containFeedback}{recoverFeedback}{closeFeedback}</> : null}
          <LocalizedDataTable density="compact" rows={state?.incidents ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'title', header: t('governancePage.incident'), render: row => row.title ?? '' },
            { id: 'severity', header: t('common.severity'), render: row => <StatusChip label={domainLabel(row.severity)} tone={governanceRiskTone(row.severity)} /> },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={governanceStatusTone(row.status)} /> },
            { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setActionIncidentId(row.id ?? ''); }} disabled={writeDisabled || !row.id}>{t('governancePage.selectForResponse')}</Button> }
          ]} />
        </Card>
        <Card padding="small" title={t('governancePage.approvalAbsenceDelegation')}>
          <FormField label={t('governancePage.primaryApprover')}><TextInput value={primary} onChange={setPrimary} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.delegate')}><TextInput value={delegate} onChange={setDelegate} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.actionScope')}><TextInput value={scope} onChange={setScope} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.expiresAt')}><TextInput value={expiresAt} onChange={setExpiresAt} type="datetime-local" disabled={writeDisabled} /></FormField>
          <Button onClick={() => { if (canWriteTenant) createDelegation.mutate(); }} disabled={writeDisabled || !expiresAt || primary === delegate} loading={createDelegation.isPending}>{t('governancePage.createDelegation')}</Button>
          <LocalizedMutationFeedback mutation={createDelegation} successMessage={t('governancePage.approvalDelegationCreated')} />
          <LocalizedDataTable density="compact" rows={state?.approvalDelegations ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'primary', header: t('governancePage.primary'), render: row => row.primaryApprover ?? '' },
            { id: 'delegate', header: t('governancePage.delegate'), render: row => row.delegateApprover ?? '' },
            { id: 'scope', header: t('common.scope'), render: row => row.actionScope ?? '' },
            { id: 'expires', header: t('common.expires'), render: row => format.dateTime(row.expiresAt) }
          ]} />
        </Card>
      </Grid>
      ) : null}
      {view === 'content' ? (
      <Grid columns={2}>
        <Card padding="small" title={t('governancePage.contentSafety')}>
          <FormField label={t('governancePage.contentReference')}><TextInput value={contentRef} onChange={setContentRef} disabled={writeDisabled} /></FormField>
          <FormField label={t('common.content')}><TextInput value={contentText} onChange={setContentText} multiline minRows={2} disabled={writeDisabled} /></FormField>
          <Button onClick={() => { if (canWriteTenant) review.mutate(); }} disabled={writeDisabled || !contentRef || !contentText} loading={review.isPending}>{t('governancePage.reviewContent')}</Button>
          <LocalizedDataTable density="compact" rows={state?.contentFindings ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'ref', header: t('common.content'), render: row => row.contentRef ?? '' },
            { id: 'category', header: t('common.category'), render: row => row.category ?? '' },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.disposition === 'Block' ? 'error' : 'warning'} /> },
            { id: 'actions', header: t('common.actions'), render: row => <Stack direction="row" wrap>
              <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) appeal.mutate(row.id ?? ''); }} disabled={writeDisabled || row.status !== 'Open'}>{t('common.appeal')}</Button>
              <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) resolveAppeal.mutate({ id: row.id ?? '', upheld: true }); }} disabled={writeDisabled || row.status !== 'UnderReview'}>{t('governancePage.uphold')}</Button>
              <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) resolveAppeal.mutate({ id: row.id ?? '', upheld: false }); }} disabled={writeDisabled || row.status !== 'UnderReview'}>{t('governancePage.overturn')}</Button>
            </Stack> }
          ]} />
          <FormField label={t('governancePage.appealReason')}><TextInput value={appealReason} onChange={setAppealReason} disabled={writeDisabled} /></FormField>
          <LocalizedMutationFeedback mutation={review} successMessage={t('governancePage.contentReviewRecorded')} />
          <LocalizedMutationFeedback mutation={appeal} successMessage={t('governancePage.contentAppealOpened')} />
          <LocalizedMutationFeedback mutation={resolveAppeal} successMessage={t('governancePage.contentAppealResolved')} />
        </Card>
        <Card padding="small" title={t('governancePage.incidentEvidence')}>
          <Select label={t('governancePage.incident')} value={incidentId} onChange={setIncidentId} options={[{ value: '', label: t('governancePage.selectIncident') }, ...(state?.incidents ?? []).map(item => ({ value: item.id ?? '', label: item.title ?? '' }))]} />
          <FormField label={t('common.evidence')}><TextInput value={evidenceText} onChange={setEvidenceText} multiline minRows={2} disabled={writeDisabled} /></FormField>
          <Stack direction="row">
            <Button onClick={() => { if (canWriteTenant) sealEvidence.mutate(); }} disabled={writeDisabled || !incidentId || !evidenceText} loading={sealEvidence.isPending}>{t('governancePage.signEvidence')}</Button>
            <Button tone="secondary" onClick={() => verifyEvidence.mutate()} disabled={!incidentId} loading={verifyEvidence.isPending}>{t('governancePage.verifyEvidence')}</Button>
          </Stack>
          {verification ? <StatusChip label={verification.valid ? t('governancePage.evidenceValid') : t('governancePage.evidenceInvalid')} tone={verification.valid ? 'success' : 'error'} /> : null}
          <LocalizedMutationFeedback mutation={sealEvidence} successMessage={t('governancePage.incidentEvidenceSealed')} />
          <LocalizedMutationFeedback mutation={verifyEvidence} showSuccess={false} />
        </Card>
        </Grid>
        ) : null}
        <ConfirmDialog
          open={canWriteTenant && pendingToolAdmission !== null}
          title={t('governancePage.admit')}
          description={pendingToolAdmission ? `${pendingToolAdmission.name}@${pendingToolAdmission.version}` : undefined}
          confirmLabel={t('governancePage.admit')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={admitTool.isPending}
          requireText={pendingToolAdmission?.name}
          requireTextLabel={pendingToolAdmission ? t('common.typeToConfirm', { value: pendingToolAdmission.name }) : undefined}
          onConfirm={() => { if (canWriteTenant && pendingToolAdmission && toolReviewer.trim() && !admitTool.isPending) admitTool.mutate(pendingToolAdmission.id); }}
          onClose={() => { if (!admitTool.isPending) setPendingToolAdmission(null); }}
        >
          <Stack spacing={2}>
            <FormField label={t('memoryPage.reviewer')}><TextInput value={toolReviewer} onChange={setToolReviewer} disabled={writeDisabled || admitTool.isPending} /></FormField>
            {admitToolFeedback}
          </Stack>
        </ConfirmDialog>
        <ConfirmDialog
          open={canWriteTenant && pendingIncidentAction !== null}
          title={pendingIncidentAction?.kind === 'contain' ? t('governancePage.recordContainment') : pendingIncidentAction?.kind === 'recover' ? t('governancePage.recordRecovery') : t('governancePage.closeWithRetrospective')}
          description={pendingIncidentAction ? `${pendingIncidentAction.title}\n${pendingIncidentAction.kind === 'contain' ? containmentAction : pendingIncidentAction.kind === 'recover' ? recoverySummary : retrospective}` : undefined}
          confirmLabel={pendingIncidentAction?.kind === 'contain' ? t('governancePage.recordContainment') : pendingIncidentAction?.kind === 'recover' ? t('governancePage.recordRecovery') : t('governancePage.closeWithRetrospective')}
          cancelLabel={t('common.cancel')}
          tone={pendingIncidentAction?.kind === 'close' ? 'danger' : 'primary'}
          loading={responsePending}
          requireText={pendingIncidentAction?.kind === 'close' ? pendingIncidentAction.title : undefined}
          requireTextLabel={pendingIncidentAction?.kind === 'close' ? t('common.typeToConfirm', { value: pendingIncidentAction.title }) : undefined}
          onConfirm={() => {
            if (!canWriteTenant || !pendingIncidentAction || responsePending) return;
            if (pendingIncidentAction.kind === 'contain') contain.mutate({ id: pendingIncidentAction.id, action: containmentAction });
            else if (pendingIncidentAction.kind === 'recover') recover.mutate({ id: pendingIncidentAction.id, summary: recoverySummary });
            else close.mutate({ id: pendingIncidentAction.id, retrospective });
          }}
          onClose={() => { if (!responsePending) setPendingIncidentAction(null); }}
        >
          {incidentActionFeedback}
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
