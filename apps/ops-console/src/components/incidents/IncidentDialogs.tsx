import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, ConfirmDialog, DetailList, FormField, Stack, StatusChip, Text, TextInput } from '@regent/ui-shared';
import { OperationsDialog } from '../OperationsDialog';
import { LocalizedErrorState } from '../LocalizedStates';
import type { CreatePlatformIncidentRequest, IncidentResolutionRequest, PlatformIncident } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';

export interface IncidentPublishPreviewProps {
  draft: CreatePlatformIncidentRequest;
  pending: boolean;
  error?: unknown;
  onClose: () => void;
  onConfirm: () => void;
}

export function IncidentPublishPreview({ draft, pending, error, onClose, onConfirm }: IncidentPublishPreviewProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  return (
    <ConfirmDialog
      open
      title={t('statusPage.previewTitle')}
      description={t('statusPage.publicPreviewNotice')}
      confirmLabel={t('statusPage.confirmPublish')}
      cancelLabel={t('common.cancel')}
      tone="danger"
      loading={pending}
      onClose={onClose}
      onConfirm={onConfirm}
    >
      <DetailList dense items={[
        { label: t('statusPage.titleLabel'), value: draft.title },
        { label: t('statusPage.severityLabel'), value: <StatusChip label={domainLabel(draft.severity)} tone={draft.severity === 'SEV1' ? 'error' : 'warning'} /> },
        { label: t('statusPage.publicImpactLabel'), value: draft.public_impact },
        { label: t('statusPage.commanderLabel'), value: draft.commander },
        { label: t('statusPage.ownerLabel'), value: draft.owner }
      ]} />
      {error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
    </ConfirmDialog>
  );
}

export interface IncidentResolutionDialogProps {
  incident: PlatformIncident;
  pending: boolean;
  error?: unknown;
  onClose: () => void;
  onConfirm: (request: IncidentResolutionRequest) => void;
}

export function IncidentResolutionDialog({ incident, pending, error, onClose, onConfirm }: IncidentResolutionDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const [resolution, setResolution] = useState('');
  const [evidenceRef, setEvidenceRef] = useState('');
  const [postmortemRef, setPostmortemRef] = useState('');
  const [submitted, setSubmitted] = useState(false);
  const requiresPostmortem = incident.severity === 'SEV1' || incident.severity === 'SEV2';
  const resolutionError = !resolution.trim() ? t('statusPage.resolutionRequired') : resolution.trim().length > 4000 ? t('statusPage.resolutionTooLong') : null;
  const evidenceError = !evidenceRef.trim() ? t('statusPage.evidenceRequired') : evidenceRef.trim().length > 1000 ? t('statusPage.evidenceTooLong') : null;
  const postmortemError = requiresPostmortem && !postmortemRef.trim()
    ? t('statusPage.postmortemRequired')
    : postmortemRef.trim().length > 1000 ? t('statusPage.postmortemTooLong') : null;
  const valid = !resolutionError && !evidenceError && !postmortemError;
  const submit = () => {
    setSubmitted(true);
    if (!valid || pending) return;
    onConfirm({ resolution: resolution.trim(), evidence_ref: evidenceRef.trim(), postmortem_ref: postmortemRef.trim() || null });
  };
  const visibleError = (error: string | null) => submitted ? error ?? undefined : undefined;

  return (
    <OperationsDialog
      open
      wide
      title={t('statusPage.resolveTitle', { title: incident.title })}
      description={t('statusPage.resolveImpactConfirmation', {
        title: incident.title,
        severity: domainLabel(incident.severity),
        impact: incident.public_impact ?? incident.message
      })}
      loading={pending}
      onClose={onClose}
      actions={<>
        <Button tone="neutral" onClick={onClose} disabled={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
        <Button tone="danger" onClick={submit} disabled={!valid} loading={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.confirmResolve')}</Button>
      </>}
    >
      <DetailList dense columns={2} items={[
        { label: t('statusPage.status'), value: domainLabel(incident.status) },
        { label: t('statusPage.started'), value: format.dateTime(incident.startedAt) },
        { label: t('statusPage.commanderLabel'), value: incident.commander },
        { label: t('statusPage.ownerLabel'), value: incident.owner }
      ]} />
      <FormField label={t('statusPage.resolutionLabel')} required error={visibleError(resolutionError)}>
        <TextInput value={resolution} onChange={setResolution} disabled={pending} multiline minRows={3} inputProps={{ 'aria-label': t('statusPage.resolutionAria') }} />
      </FormField>
      <FormField label={t('statusPage.evidenceLabel')} required error={visibleError(evidenceError)}>
        <TextInput value={evidenceRef} onChange={setEvidenceRef} disabled={pending} inputProps={{ 'aria-label': t('statusPage.evidenceAria') }} />
      </FormField>
      <FormField label={t('statusPage.postmortemLabel')} required={requiresPostmortem} error={visibleError(postmortemError)}>
        <TextInput value={postmortemRef} onChange={setPostmortemRef} disabled={pending} inputProps={{ 'aria-label': t('statusPage.postmortemAria') }} />
      </FormField>
      {error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
    </OperationsDialog>
  );
}

export interface IncidentDetailDialogProps {
  incident: PlatformIncident;
  canWrite: boolean;
  acknowledgePending: boolean;
  onClose: () => void;
  onAcknowledge: () => void;
  onResolve: () => void;
}

export function IncidentDetailDialog({
  incident, canWrite, acknowledgePending, onClose, onAcknowledge, onResolve
}: IncidentDetailDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  return (
    <OperationsDialog
      open
      wide
      title={incident.title}
      onClose={onClose}
      actions={<>
        <Button tone="neutral" onClick={onClose} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
        {canWrite && incident.status !== 'Resolved' ? <>
          <Button tone="secondary" onClick={onAcknowledge} disabled={incident.status === 'Acknowledged' || acknowledgePending} loading={acknowledgePending}
            sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.acknowledge')}</Button>
          <Button tone="danger" onClick={onResolve} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('statusPage.resolve')}</Button>
        </> : null}
      </>}
    >
      <Stack direction="row" spacing={1} wrap>
        <StatusChip label={domainLabel(incident.severity)} tone={incident.severity === 'SEV1' ? 'error' : 'warning'} />
        <StatusChip label={domainLabel(incident.status)} tone={incident.status === 'Resolved' ? 'success' : 'warning'} />
      </Stack>
      <DetailList dense columns={2} items={[
        { label: t('statusPage.internalMessageLabel'), value: incident.message },
        { label: t('statusPage.publicImpactLabel'), value: incident.public_impact ?? t('common.notProvided') },
        { label: t('statusPage.commanderLabel'), value: incident.commander },
        { label: t('statusPage.ownerLabel'), value: incident.owner },
        { label: t('statusPage.started'), value: format.dateTime(incident.startedAt) },
        { label: t('statusPage.acknowledgedAt'), value: incident.acknowledged_at ? format.dateTime(incident.acknowledged_at) : t('common.never') },
        { label: t('statusPage.resolvedAt'), value: incident.resolvedAt ? format.dateTime(incident.resolvedAt) : t('common.never') },
        { label: t('statusPage.resolutionLabel'), value: incident.resolution ?? t('common.notProvided') },
        { label: t('statusPage.evidenceLabel'), value: incident.evidence_refs.length ? incident.evidence_refs.join('\n') : t('common.notProvided') },
        { label: t('statusPage.postmortemLabel'), value: incident.postmortem_ref ?? t('common.notProvided') }
      ]} />
      <Stack spacing={1}>
        <Text variant="h3">{t('statusPage.timelineTitle')}</Text>
        {incident.timeline.length ? incident.timeline.map((entry, index) => (
          <Stack key={`${entry.at}-${entry.action}-${index}`} spacing={0.5} sx={{ borderLeft: 2, borderColor: 'divider', pl: 1.5 }}>
            <Text variant="caption">{format.dateTime(entry.at)} · {entry.actor} · {domainLabel(entry.action)}</Text>
            <Text variant="body">{entry.message}</Text>
            {entry.request_id ? <Text variant="caption">{t('statusPage.requestIdValue', { id: entry.request_id })}</Text> : null}
            {entry.evidence_refs.length ? <Text variant="caption">{t('statusPage.evidenceRefsValue', { refs: entry.evidence_refs.join(', ') })}</Text> : null}
          </Stack>
        )) : <Text variant="secondary">{t('statusPage.noTimeline')}</Text>}
      </Stack>
    </OperationsDialog>
  );
}
