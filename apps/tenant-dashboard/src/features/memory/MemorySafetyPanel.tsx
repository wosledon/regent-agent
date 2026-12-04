import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Button, Card, ConfirmDialog, FormField, Grid, MetricCard, SectionHeader, Select, Stack, StatusChip, Text, TextInput } from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useAuth } from '../../app/useAuth';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { localizedGenericReasonDefaults, localizedSpecificTextError } from '../../lib/localizedValidation';
import { canManageMemory, getTenantAccess } from '../../app/accessPolicy';

type Finding = Awaited<ReturnType<typeof api.memoryFindings>>[number];
type Correction = Awaited<ReturnType<typeof api.memoryCorrections>>[number];
type SafetyCommand =
  | { kind: 'quarantine'; finding: Finding }
  | { kind: 'appeal'; finding: Finding }
  | { kind: 'review'; finding: Finding; release: boolean }
  | { kind: 'createCorrection' }
  | { kind: 'approveCorrection'; correction: Correction };

interface MemorySafetyPanelProps {
  onChanged: () => void | Promise<void>;
}

export function MemorySafetyPanel({ onChanged }: MemorySafetyPanelProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const { session } = useAuth();
  const canManage = canManageMemory(getTenantAccess(session));
  const [reviewer, setReviewer] = useState(session?.displayName ?? session?.email ?? '');
  const [findingId, setFindingId] = useState('');
  const [claimId, setClaimId] = useState('');
  const [correctionContent, setCorrectionContent] = useState('');
  const [correctionReason, setCorrectionReason] = useState('');
  const [appealReason, setAppealReason] = useState('');
  const [quarantineReason, setQuarantineReason] = useState('');
  const [quarantineScope, setQuarantineScope] = useState('organization');
  const [reviewResolution, setReviewResolution] = useState('');
  const [pending, setPending] = useState<SafetyCommand | null>(null);
  const findings = useQuery({ queryKey: ['memory-findings'], queryFn: api.memoryFindings });
  const corrections = useQuery({ queryKey: ['memory-corrections'], queryFn: api.memoryCorrections });
  const safety = useMutation({
    mutationFn: async (command: SafetyCommand) => {
      if (command.kind !== 'appeal' && !canManage) throw new Error(t('common.notAvailable'));
      switch (command.kind) {
        case 'quarantine':
          return api.quarantineMemoryFinding(command.finding.id, reviewer.trim(), quarantineReason.trim(), quarantineScope);
        case 'appeal':
          return api.appealMemoryFinding(command.finding.id, appealReason.trim(), session?.displayName ?? session?.email ?? reviewer.trim());
        case 'review':
          return api.reviewMemoryAppeal(command.finding.id, reviewer.trim(), reviewResolution.trim(), command.release);
        case 'createCorrection':
          return api.createMemoryCorrection({ claimId: claimId.trim(), content: correctionContent.trim(), reason: correctionReason.trim(), reviewerId: reviewer.trim(), findingId: findingId.trim() || undefined });
        case 'approveCorrection':
          return api.approveMemoryCorrection(command.correction.id, reviewer.trim());
      }
    },
    onSuccess: async (_result, command) => {
      if (command.kind === 'createCorrection') setCorrectionContent('');
      if (command.kind === 'appeal') setAppealReason('');
      if (command.kind === 'review') setReviewResolution('');
      if (command.kind !== 'createCorrection') setPending(null);
      await onChanged();
    }
  });

  if (findings.isLoading || corrections.isLoading) return <LocalizedLoadingState />;
  if (findings.error || corrections.error) return <LocalizedErrorState error={findings.error ?? corrections.error} />;

  const findingRows = findings.data ?? [];
  const correctionRows = corrections.data ?? [];
  const prepareCorrection = (finding: Finding) => {
    setFindingId(finding.id);
    setClaimId(finding.claimId);
  };
  const safetyFeedback = <LocalizedMutationFeedback mutation={safety} successMessage={t('memoryPage.memorySafetyActionCompleted')} />;
  const pendingKind = safety.isPending ? safety.variables.kind : '';
  const reviewerReady = !!reviewer.trim();
  const correctionReady = reviewerReady && !!claimId.trim() && !!correctionContent.trim() && !!correctionReason.trim();
  const quarantineReady = reviewerReady && !!quarantineReason.trim();
  const appealReady = !!appealReason.trim() && !!(session?.displayName ?? session?.email ?? reviewer.trim());
  const reviewReady = reviewerReady && !!reviewResolution.trim();
  const pendingReady = pending?.kind === 'quarantine' ? quarantineReady
    : pending?.kind === 'appeal' ? appealReady
      : pending?.kind === 'review' ? reviewReady
        : pending?.kind === 'approveCorrection' ? reviewerReady : false;
  const pendingDescription = pending?.kind === 'quarantine' || pending?.kind === 'appeal' || pending?.kind === 'review'
    ? `${pending.finding.claimId}\n${pending.finding.reason ?? ''}`
    : pending?.kind === 'approveCorrection' ? `${pending.correction.claimId}\n${pending.correction.reason}` : undefined;
  const openFindings = findingRows.filter(finding => finding.status === 'Open').length;
  const quarantinedFindings = findingRows.filter(finding => finding.status === 'Quarantined').length;
  const appealedFindings = findingRows.filter(finding => finding.status === 'Appealed').length;
  const pendingCorrections = correctionRows.filter(correction => correction.status === 'PendingReview').length;

  return (
    <Stack spacing={3}>
      <Grid columns={4}>
        <MetricCard label={t('memoryPage.poisoningFindings')} value={format.number(openFindings)} tone={openFindings > 0 ? 'error' : 'default'} icon="security" />
        <MetricCard label={t('common.domain.quarantined')} value={format.number(quarantinedFindings)} tone={quarantinedFindings > 0 ? 'warning' : 'default'} icon="governance" />
        <MetricCard label={t('common.domain.appealed')} value={format.number(appealedFindings)} tone={appealedFindings > 0 ? 'warning' : 'default'} icon="approval" />
        <MetricCard label={t('memoryPage.correctionTasks')} value={format.number(pendingCorrections)} tone={pendingCorrections > 0 ? 'warning' : 'default'} icon="edit" />
      </Grid>
      <Stack spacing={2}>
        <SectionHeader title={t('memoryPage.poisoningFindings')} action={<StatusChip label={format.number(findingRows.length)} tone={findingRows.length > 0 ? 'warning' : 'neutral'} />} />
        <Card padding="small">
          <LocalizedDataTable
            rows={findingRows}
            getRowId={row => row.id}
            density="compact"
            minWidth={980}
            emptyTitle={t('memoryPage.noMemoryFindings')}
            columns={[
              { id: 'rule', header: t('memoryPage.rule'), render: row => <Stack spacing={0.25}><Text variant="mono">{domainLabel(row.ruleId)}</Text><Text variant="caption">{row.claimId}</Text></Stack> },
              { id: 'risk', header: t('memoryPage.risk'), render: row => <StatusChip label={domainLabel(row.riskLevel)} tone={row.riskLevel === 'High' ? 'error' : 'warning'} /> },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Released' || row.status === 'Corrected' ? 'success' : 'warning'} /> },
              { id: 'evidence', header: t('common.evidence'), render: row => <Stack spacing={0.25}><Text variant="secondary">{row.reason || t('common.notAvailable')}</Text><Text variant="mono">{(row.evidenceRefs ?? []).join(' · ') || t('common.notAvailable')}</Text></Stack> },
              { id: 'review', header: t('common.review'), render: row => <Stack spacing={0.25}><Text variant="caption">{row.reviewedBy ?? t('common.unknown')}</Text><Text variant="caption">{row.resolution ?? t('common.notAvailable')}</Text><Text variant="caption">{t('common.expires')}: {row.reviewDueAt ? format.dateTime(row.reviewDueAt) : t('common.notAvailable')}</Text></Stack> },
              { id: 'actions', header: t('common.actions'), render: row => <Stack spacing={0.75}>
                <Stack direction="row" wrap spacing={0.5}>
                  {row.status === 'Open' ? <Button tone="danger" size="small" disabled={!canManage || !quarantineReady || safety.isPending} onClick={() => setPending({ kind: 'quarantine', finding: row })}>{t('memoryPage.quarantine')}</Button> : null}
                  {row.status === 'Quarantined' ? <Button tone="neutral" size="small" disabled={!appealReady || safety.isPending} onClick={() => setPending({ kind: 'appeal', finding: row })}>{t('common.appeal')}</Button> : null}
                  {row.status === 'Appealed' ? <Button tone="secondary" size="small" disabled={!canManage || !reviewReady || safety.isPending} onClick={() => setPending({ kind: 'review', finding: row, release: true })}>{t('common.release')}</Button> : null}
                  {row.status === 'Appealed' ? <Button tone="danger" size="small" disabled={!canManage || !reviewReady || safety.isPending} onClick={() => setPending({ kind: 'review', finding: row, release: false })}>{t('memoryPage.keepQuarantined')}</Button> : null}
                  {row.status !== 'Corrected' ? <Button tone="neutral" size="small" disabled={safety.isPending} onClick={() => prepareCorrection(row)}>{t('memoryPage.prepareCorrection')}</Button> : null}
                </Stack>
              </Stack> }
            ]}
          />
        </Card>
      </Stack>
      <Grid columns={2}>
        <Card title={t('memoryPage.independentReviewer')} headingLevel="h3" padding="small">
          <Stack spacing={2}>
            <FormField label={t('memoryPage.independentReviewer')}><TextInput value={reviewer} onChange={setReviewer} placeholder={t('memoryPage.reviewerIdentity')} /></FormField>
            <Text variant="label">{t('memoryPage.quarantine')}</Text>
            <FormField label={t('memoryPage.quarantineReason')}><TextInput value={quarantineReason} onChange={setQuarantineReason} placeholder={t('memoryPage.evidenceBasedSafetyReason')} /></FormField>
            <Select label={t('memoryPage.quarantineScope')} value={quarantineScope} onChange={setQuarantineScope} options={[
              { value: 'personal', label: domainLabel('personal') }, { value: 'organization', label: domainLabel('organization') }, { value: 'knowledge_base', label: domainLabel('knowledge_base') }
            ]} />
            <Text variant="label">{t('common.appeal')}</Text>
            <FormField label={t('memoryPage.appealReason')}><TextInput value={appealReason} onChange={setAppealReason} placeholder={t('memoryPage.evidenceForAppeal')} /></FormField>
            <Text variant="label">{t('common.review')}</Text>
            <FormField label={t('memoryPage.appealReviewResolution')}><TextInput value={reviewResolution} onChange={setReviewResolution} placeholder={t('memoryPage.actualReviewFindingsAndResolution')} /></FormField>
          </Stack>
        </Card>
        <Card title={t('memoryPage.independentCorrection')} headingLevel="h3" padding="small">
          <Stack spacing={2}>
            <FormField label={t('memoryPage.claimID')}><TextInput value={claimId} onChange={setClaimId} placeholder={t('memoryPage.selectAFindingOrEnterAClaimId')} /></FormField>
            <FormField label={t('memoryPage.findingID')}><TextInput value={findingId} onChange={setFindingId} placeholder={t('memoryPage.optionalFindingId')} /></FormField>
            <FormField label={t('memoryPage.proposedContent')}><TextInput multiline minRows={2} value={correctionContent} onChange={setCorrectionContent} placeholder={t('memoryPage.correctedClaim')} /></FormField>
            <FormField label={t('common.reason')}><TextInput value={correctionReason} onChange={setCorrectionReason} placeholder={t('memoryPage.reasonForIndependentCorrection')} /></FormField>
            <Button size="small" disabled={!canManage || !correctionReady || safety.isPending} loading={pendingKind === 'createCorrection'} onClick={() => safety.mutate({ kind: 'createCorrection' })}>{t('memoryPage.createCorrection')}</Button>
          </Stack>
        </Card>
      </Grid>
      <Stack spacing={2}>
        <SectionHeader title={t('memoryPage.correctionTasks')} action={<StatusChip label={format.number(correctionRows.length)} tone={pendingCorrections > 0 ? 'warning' : 'neutral'} />} />
        <Card padding="small">
          <LocalizedDataTable rows={correctionRows} getRowId={row => row.id} density="compact" minWidth={860} emptyTitle={t('memoryPage.noCorrectionTasks')} columns={[
            { id: 'claim', header: t('memoryPage.claim'), render: row => <Stack spacing={0.25}><Text variant="mono">{row.claimId}</Text><Text variant="caption">{row.findingId ?? t('common.notAvailable')}</Text></Stack> },
            { id: 'reviewer', header: t('memoryPage.reviewer'), render: row => row.reviewerId ?? domainLabel('Unassigned') },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Completed' ? 'success' : 'warning'} /> },
            { id: 'proposal', header: t('memoryPage.proposal'), render: row => <Stack spacing={0.25}><Text variant="secondary">{row.proposedContent ?? t('memoryPage.proposalRequired')}</Text><Text variant="caption">{row.reason}</Text></Stack> },
            { id: 'created', header: t('common.created'), render: row => format.dateTime(row.createdAt) },
            { id: 'action', header: t('common.action'), render: row => row.status === 'PendingReview' && row.proposedContent
              ? <Button tone="secondary" size="small" disabled={!canManage || !reviewerReady || safety.isPending} onClick={() => setPending({ kind: 'approveCorrection', correction: row })}>{t('memoryPage.approveCorrection')}</Button> : <StatusChip label={domainLabel(row.status)} tone={row.status === 'Completed' ? 'success' : 'neutral'} /> }
          ]} />
        </Card>
      </Stack>
      {pending === null ? safetyFeedback : null}
      <ConfirmDialog
        open={pending !== null}
        title={pending?.kind === 'quarantine' ? t('memoryPage.quarantine') : pending?.kind === 'appeal' ? t('common.appeal') : pending?.kind === 'review' ? pending.release ? t('common.release') : t('memoryPage.keepQuarantined') : t('memoryPage.approveCorrection')}
        description={pendingDescription}
        confirmLabel={pending?.kind === 'quarantine' ? t('memoryPage.quarantine') : pending?.kind === 'appeal' ? t('common.appeal') : pending?.kind === 'review' ? pending.release ? t('common.release') : t('memoryPage.keepQuarantined') : t('memoryPage.approveCorrection')}
        cancelLabel={t('common.cancel')}
        tone={pending?.kind === 'quarantine' || pending?.kind === 'review' && !pending.release ? 'danger' : 'primary'}
        loading={safety.isPending}
        onConfirm={() => { if (pending && (pending.kind === 'appeal' || canManage) && pendingReady && !safety.isPending) safety.mutate(pending); }}
        onClose={() => { if (!safety.isPending) setPending(null); }}
      >
        <Stack spacing={2}>
          <FormField label={t('memoryPage.reviewer')}><TextInput value={reviewer} onChange={setReviewer} disabled={safety.isPending} /></FormField>
          {pending?.kind === 'quarantine' ? <>
            <FormField label={t('memoryPage.quarantineReason')}><TextInput value={quarantineReason} onChange={setQuarantineReason} multiline minRows={2} disabled={safety.isPending} /></FormField>
            <Select label={t('memoryPage.quarantineScope')} value={quarantineScope} onChange={setQuarantineScope} disabled={safety.isPending} options={[
              { value: 'personal', label: domainLabel('personal') }, { value: 'organization', label: domainLabel('organization') }, { value: 'knowledge_base', label: domainLabel('knowledge_base') }
            ]} />
          </> : null}
          {pending?.kind === 'appeal' ? <FormField label={t('memoryPage.appealReason')}><TextInput value={appealReason} onChange={setAppealReason} multiline minRows={2} disabled={safety.isPending} /></FormField> : null}
          {pending?.kind === 'review' ? <FormField label={t('memoryPage.appealReviewResolution')}><TextInput value={reviewResolution} onChange={setReviewResolution} multiline minRows={2} disabled={safety.isPending} /></FormField> : null}
          {!pendingReady ? <Text color="error">{localizedSpecificTextError(pending?.kind === 'appeal' ? appealReason : pending?.kind === 'review' ? reviewResolution : pending?.kind === 'quarantine' ? quarantineReason : reviewer, t('common.reason'), localizedGenericReasonDefaults(t), t)}</Text> : null}
          {safetyFeedback}
        </Stack>
      </ConfirmDialog>
    </Stack>
  );
}
