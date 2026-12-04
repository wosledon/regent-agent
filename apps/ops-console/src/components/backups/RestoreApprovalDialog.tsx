import { useState } from 'react';
import { Dialog, DialogActions, DialogContent, DialogTitle } from '@mui/material';
import { useTranslation } from 'react-i18next';
import { Button, DetailList, FormField, Stack, Text, TextInput } from '@regent/ui-shared';
import type { BackupJob, RestoreJob, RestoreVerificationMode } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import { effectiveRestoreMeasurementStatus, isOriginalApprover, isSelfApproval, restoreMeasurementStatusResource } from './backupPresentation';
import { restoreApprovalEvidence } from './restoreEvidence';

export interface RestoreApprovalInput {
  resolution: string;
  evidenceRef: string;
  verificationMode: RestoreVerificationMode;
}

interface RestoreApprovalDialogProps {
  approval: RestoreJob;
  jobs: readonly BackupJob[];
  operatorId: string;
  isMobile: boolean;
  pending: boolean;
  evidencePending: boolean;
  evidenceError: unknown;
  error: unknown;
  onClose: () => void;
  onConfirm: (input: RestoreApprovalInput) => void;
}

function hasNonBlankText(value: string | null | undefined): value is string {
  return typeof value === 'string' && value.trim().length > 0;
}

export function RestoreApprovalDialog({ approval, jobs, operatorId, isMobile, pending, evidencePending, evidenceError, error, onClose, onConfirm }: RestoreApprovalDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const [resolution, setResolution] = useState(approval.resolution ?? '');
  const [evidenceRef, setEvidenceRef] = useState(approval.evidenceRef ?? '');
  const selfApproval = isSelfApproval(approval, operatorId);
  const reconciliation = approval.status.toLowerCase() === 'approvalattempted';
  const originalApprover = isOriginalApprover(approval, operatorId);
  const originalResolution = approval.resolution;
  const originalEvidenceRef = approval.evidenceRef;
  const originalVerificationMode = approval.verificationMode;
  const reconciliationDataComplete = hasNonBlankText(approval.approvalAttemptId)
    && hasNonBlankText(approval.approvalRequestHash)
    && hasNonBlankText(approval.reportSha256)
    && hasNonBlankText(approval.approvedAt)
    && hasNonBlankText(approval.evidenceSha256)
    && hasNonBlankText(originalResolution)
    && hasNonBlankText(originalEvidenceRef)
    && originalVerificationMode === 'isolated-manifest';
  const evidence = restoreApprovalEvidence(approval, jobs);
  const measurementStatus = effectiveRestoreMeasurementStatus(approval);
  const profileComponents = approval.profileComponents ?? [];
  const backupComponents = approval.backupComponents ?? [];
  const canConfirm = !selfApproval && evidence.complete && !evidencePending && !evidenceError
    && (!reconciliation || (originalApprover && reconciliationDataComplete))
    && Boolean(resolution.trim()) && Boolean(evidenceRef.trim()) && !pending;
  const errorCode = typeof error === 'object' && error !== null && 'code' in error ? error.code : null;
  const errorMessage = errorCode === 'SELF_APPROVAL_FORBIDDEN' ? t('backupsPage.selfApprovalExplanation')
    : errorCode === 'IDEMPOTENCY_CONFLICT' ? t('backupsPage.approvalAttemptConflict') : localizedOpsErrorMessage(error, t);
  const evidenceBlocked = !evidence.complete || evidencePending || Boolean(evidenceError);
  const actionStyle = isMobile ? { width: '100%', minHeight: 44 } : undefined;
  const confirm = () => {
    if (!canConfirm) return;
    if (reconciliation) {
      if (!reconciliationDataComplete || !originalResolution || !originalEvidenceRef || originalVerificationMode !== 'isolated-manifest') return;
      onConfirm({ resolution: originalResolution, evidenceRef: originalEvidenceRef, verificationMode: originalVerificationMode });
      return;
    }
    onConfirm({ resolution: resolution.trim(), evidenceRef: evidenceRef.trim(), verificationMode: 'isolated-manifest' });
  };

  return <Dialog open onClose={pending ? undefined : onClose} fullWidth maxWidth="sm" aria-labelledby="restore-approval-title" data-testid="restore-approval-dialog">
    <DialogTitle id="restore-approval-title">{t(reconciliation ? 'backupsPage.reconcileRestore' : 'backupsPage.approveRestore')}</DialogTitle>
    <DialogContent>
      <Stack spacing={2} sx={{ pt: 0.5 }}>
        <DetailList dense columns={2} items={[
          { label: t('backupsPage.requester'), value: approval.requester },
          { label: t('backupsPage.approver'), value: approval.approver || t('common.notProvided') },
          { label: t('backupsPage.approvalRef'), value: approval.approvalRef || t('common.notProvided'), mono: true },
          { label: t('backupsPage.scope'), value: domainLabel(approval.scope) },
          ...(approval.scope === 'Tenant' ? [{ label: t('backupsPage.tenant'), value: approval.tenantId ?? t('common.notProvided') }] : []),
          { label: t('backupsPage.profileVersion'), value: approval.profileVersion ?? t('common.notProvided') },
          { label: t('backupsPage.backupSets'), value: evidence.backupSetIds.length ? format.list(evidence.backupSetIds) : t('common.notProvided') },
          { label: t('backupsPage.sharedRecoveryPointLabel'), value: evidence.snapshotAt ? format.dateTime(evidence.snapshotAt) : t('common.notProvided') },
          { label: t('backupsPage.measurementStatus'), value: t(restoreMeasurementStatusResource(measurementStatus)) },
          { label: t('backupsPage.profileComponents'), value: profileComponents.length ? format.list(profileComponents.map(component => domainLabel(component))) : t('common.notProvided') },
          { label: t('backupsPage.backupComponents'), value: backupComponents.length ? format.list(backupComponents.map(component => domainLabel(component))) : t('common.notProvided') }
        ]} />
        <Text variant="caption">{t('backupsPage.manifestVerificationExplanation')}</Text>
        {reconciliation ? <Text color="warning" variant="caption">{t('backupsPage.approvalAttemptedExplanation')}</Text> : null}
        {evidencePending ? <LocalizedLoadingState inline /> : null}
        {evidenceError ? <LocalizedErrorState inline message={localizedOpsErrorMessage(evidenceError, t)} /> : null}
        {!evidence.complete && !evidencePending && !evidenceError ? <Text color="error" variant="caption">{t(reconciliation ? 'backupsPage.approvalReconciliationEvidenceIncomplete' : 'backupsPage.approvalEvidenceIncomplete')}</Text> : null}
        {reconciliation && !reconciliationDataComplete ? <Text color="error" variant="caption">{t('backupsPage.approvalAttemptIncomplete')}</Text> : null}
        {reconciliation && !selfApproval && !originalApprover ? <Text color="error" variant="caption">{t('backupsPage.approvalReconcilerRequired')}</Text> : null}
        {selfApproval ? <Text color="error" variant="caption">{t('backupsPage.selfApprovalExplanation')}</Text> : null}
        <FormField label={t('backupsPage.resolution')} hint={t('backupsPage.resolutionHint')} required>
          <TextInput value={resolution} onChange={setResolution} disabled={pending || selfApproval || evidenceBlocked || reconciliation} multiline minRows={3} inputProps={{ maxLength: 2000, 'aria-label': t('backupsPage.resolution') }} />
        </FormField>
        <FormField label={t('backupsPage.evidenceRef')} hint={t('backupsPage.evidenceHint')} required>
          <TextInput value={evidenceRef} onChange={setEvidenceRef} disabled={pending || selfApproval || evidenceBlocked || reconciliation} inputProps={{ maxLength: 2000, 'aria-label': t('backupsPage.evidenceRef') }} />
        </FormField>
        <FormField label={t('backupsPage.verificationMode')}>
          <TextInput value={!reconciliation || originalVerificationMode === 'isolated-manifest' ? t('backupsPage.verificationModeValue') : t('common.notProvided')} disabled inputProps={{ 'aria-label': t('backupsPage.verificationMode') }} />
        </FormField>
        {error ? <LocalizedErrorState inline message={errorMessage} /> : null}
      </Stack>
    </DialogContent>
    <DialogActions sx={{ px: 3, pb: 2.5 }}>
      <Stack direction={isMobile ? 'column' : 'row'} spacing={1} sx={{ width: isMobile ? '100%' : 'auto' }}>
        <Button tone="neutral" onClick={onClose} disabled={pending} sx={actionStyle}>{t('common.cancel')}</Button>
        <Button tone="danger" onClick={confirm} disabled={!canConfirm} loading={pending} sx={actionStyle}>{t(reconciliation ? 'backupsPage.reconcileRestore' : 'backupsPage.approveRestore')}</Button>
      </Stack>
    </DialogActions>
  </Dialog>;
}
