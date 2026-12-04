import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, DetailList, FormField, Select, Stack, StatusChip, Text, TextInput } from '@regent/ui-shared';
import { OperationsDialog } from '../OperationsDialog';
import { LocalizedErrorState } from '../LocalizedStates';
import type { AlertRecord } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { alertTone } from '../../lib/observabilityPresentation';

export interface AlertResolutionDialogProps {
  alert: AlertRecord;
  pending: boolean;
  error?: unknown;
  onClose: () => void;
  onConfirm: (resolution: string) => void;
}

export function AlertResolutionDialog({ alert, pending, error, onClose, onConfirm }: AlertResolutionDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const [resolution, setResolution] = useState('');
  const [submitted, setSubmitted] = useState(false);
  const trimmed = resolution.trim();
  const validation = !trimmed ? t('observabilityPage.resolutionRequired') : trimmed.length > 2000 ? t('observabilityPage.resolutionTooLong') : null;
  const submit = () => {
    setSubmitted(true);
    if (!validation && !pending) onConfirm(trimmed);
  };
  return <OperationsDialog open title={t('observabilityPage.resolveAlertTitle', { slo: alert.sloName })}
    description={t('observabilityPage.resolveAlertImpact', { impact: alert.message })} loading={pending} onClose={onClose}
    actions={<>
      <Button tone="neutral" onClick={onClose} disabled={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
      <Button tone="danger" onClick={submit} disabled={Boolean(validation)} loading={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.confirmResolve')}</Button>
    </>}>
    <DetailList dense columns={2} items={[
      { label: t('observabilityPage.level'), value: domainLabel(alert.level) },
      { label: t('observabilityPage.status'), value: domainLabel(alert.status) },
      { label: t('observabilityPage.tenant'), value: alert.tenantId || t('common.notProvided') },
      { label: t('observabilityPage.service'), value: alert.serviceName || t('common.notProvided') },
      { label: t('observabilityPage.fingerprint'), value: alert.fingerprint, mono: true }
    ]} />
    <FormField label={t('observabilityPage.resolutionLabel')} required error={submitted ? validation ?? undefined : undefined} hint={t('observabilityPage.resolutionHint')}>
      <TextInput value={resolution} onChange={setResolution} disabled={pending} multiline minRows={4} inputProps={{ 'aria-label': t('observabilityPage.resolutionAria') }} />
    </FormField>
    {error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
  </OperationsDialog>;
}

export interface SilenceDialogProps {
  alert: AlertRecord;
  pending: boolean;
  error?: unknown;
  onClose: () => void;
  onConfirm: (reason: string, minutes: number) => void;
}

export function SilenceDialog({ alert, pending, error, onClose, onConfirm }: SilenceDialogProps) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  const [reason, setReason] = useState('');
  const [minutes, setMinutes] = useState('60');
  const [submitted, setSubmitted] = useState(false);
  const trimmed = reason.trim();
  const validation = trimmed.length < 5 ? t('observabilityPage.silenceReasonRequired') : trimmed.length > 1000 ? t('observabilityPage.silenceReasonTooLong') : null;
  const submit = () => {
    setSubmitted(true);
    if (!validation && !pending) onConfirm(trimmed, Number(minutes));
  };
  return <OperationsDialog open title={t('observabilityPage.silenceTitle', { slo: alert.sloName })}
    description={t('observabilityPage.silenceConfirmation', { fingerprint: alert.fingerprint, duration: format.duration(Number(minutes), 'minute') })}
    loading={pending} onClose={onClose} actions={<>
      <Button tone="neutral" onClick={onClose} disabled={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
      <Button tone="primary" onClick={submit} disabled={Boolean(validation)} loading={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.confirmSilence')}</Button>
    </>}>
    <DetailList dense columns={2} items={[
      { label: t('observabilityPage.tenant'), value: alert.tenantId || t('common.notProvided') },
      { label: t('observabilityPage.service'), value: alert.serviceName || t('common.notProvided') },
      { label: t('observabilityPage.fingerprint'), value: alert.fingerprint, mono: true },
      { label: t('observabilityPage.impact'), value: alert.message }
    ]} />
    <FormField label={t('observabilityPage.silenceReasonLabel')} required error={submitted ? validation ?? undefined : undefined} hint={t('observabilityPage.silenceReasonHint')}>
      <TextInput value={reason} onChange={setReason} disabled={pending} multiline minRows={3} inputProps={{ 'aria-label': t('observabilityPage.silenceReasonAria') }} />
    </FormField>
    <FormField label={t('observabilityPage.silenceExpiryLabel')} required>
      <Select label={t('observabilityPage.silenceExpiryLabel')} value={minutes} disabled={pending} onChange={setMinutes}
        options={['15', '30', '60', '120', '240'].map(value => ({ value, label: format.duration(Number(value), 'minute') }))} />
    </FormField>
    {error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
  </OperationsDialog>;
}

export interface AlertDetailDialogProps {
  alert: AlertRecord;
  canWrite: boolean;
  acknowledgePending: boolean;
  resolvePending: boolean;
  onClose: () => void;
  onAcknowledge: () => void;
  onResolve: () => void;
  onSilence: () => void;
}

export function AlertDetailDialog({
  alert, canWrite, acknowledgePending, resolvePending, onClose, onAcknowledge, onResolve, onSilence
}: AlertDetailDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const nullable = (value: string | null) => value ?? t('common.notProvided');
  return <OperationsDialog open wide title={alert.sloName} onClose={onClose} actions={<>
    <Button tone="neutral" onClick={onClose} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
    {canWrite && alert.status !== 'Resolved' ? <>
      <Button tone="secondary" onClick={onAcknowledge} disabled={alert.status === 'Acknowledged' || alert.status === 'Silenced' || acknowledgePending}
        loading={acknowledgePending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.acknowledge')}</Button>
      <Button tone="primary" onClick={onSilence} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.silence')}</Button>
      <Button tone="danger" onClick={onResolve} disabled={resolvePending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.resolve')}</Button>
    </> : null}
  </>}>
    <Stack direction="row" spacing={1} wrap>
      <StatusChip label={domainLabel(alert.level)} tone={alertTone(alert.status, alert.level)} />
      <StatusChip label={domainLabel(alert.status)} tone={alertTone(alert.status, alert.level)} />
    </Stack>
    <DetailList dense columns={2} items={[
      { label: t('observabilityPage.impact'), value: alert.message },
      { label: t('observabilityPage.runbook'), value: alert.runbook || t('common.notProvided'), mono: true },
      { label: t('observabilityPage.tenant'), value: alert.tenantId || t('common.notProvided') },
      { label: t('observabilityPage.service'), value: alert.serviceName || t('common.notProvided') },
      { label: t('observabilityPage.fingerprint'), value: alert.fingerprint, mono: true },
      { label: t('observabilityPage.traceId'), value: nullable(alert.traceId), mono: true },
      { label: t('observabilityPage.owner'), value: alert.owner },
      { label: t('observabilityPage.acknowledgedBy'), value: nullable(alert.acknowledgedBy) },
      { label: t('observabilityPage.resolvedBy'), value: nullable(alert.resolvedBy) },
      { label: t('observabilityPage.resolutionLabel'), value: nullable(alert.resolution) },
      { label: t('observabilityPage.createdAt'), value: format.dateTime(alert.createdAt) },
      { label: t('observabilityPage.updatedAt'), value: format.dateTime(alert.updatedAt) },
      { label: t('observabilityPage.acknowledgedAt'), value: alert.acknowledgedAt ? format.dateTime(alert.acknowledgedAt) : t('common.never') },
      { label: t('observabilityPage.resolvedAt'), value: alert.resolvedAt ? format.dateTime(alert.resolvedAt) : t('common.never') }
    ]} />
    <Stack spacing={1}>
      <Text variant="h3">{t('observabilityPage.historyTitle')}</Text>
      {alert.history.length ? alert.history.map((entry, index) => <Stack key={`${entry.at}-${entry.action}-${index}`} spacing={0.5} sx={{ borderLeft: 2, borderColor: 'divider', pl: 1.5 }}>
        <Text variant="caption">{format.dateTime(entry.at)} · {entry.actor} · {domainLabel(entry.action)} · {domainLabel(entry.status)}</Text>
        {entry.message ? <Text variant="body">{entry.message}</Text> : null}
        {entry.request_id ? <Text variant="caption">{t('observabilityPage.requestIdValue', { id: entry.request_id })}</Text> : null}
        {entry.sub_action ? <Text variant="caption">{t('observabilityPage.subActionValue', { action: domainLabel(entry.sub_action) })}</Text> : null}
      </Stack>) : <Text variant="secondary">{t('observabilityPage.noHistory')}</Text>}
    </Stack>
  </OperationsDialog>;
}
