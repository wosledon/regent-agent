import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DetailList, EmptyState, Stack, StatusChip, Text } from '@regent/ui-shared';
import type { AlertRecord, AlertSilenceRecord, SloDefinition } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useOpsFormatter } from '../../lib/formatting';
import { alertTone, isActiveSilence } from '../../lib/observabilityPresentation';

const mobileAction = { width: '100%', minHeight: 44 };

export interface SloDefinitionListProps {
  definitions: readonly SloDefinition[];
  canWrite: boolean;
  isMobile: boolean;
  pendingName?: string;
  onEdit: (definition: SloDefinition) => void;
  onDelete: (definition: SloDefinition) => void;
}

export function SloDefinitionList({ definitions, canWrite, isMobile, pendingName, onEdit, onDelete }: SloDefinitionListProps) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  if (!definitions.length) return <EmptyState title={t('observabilityPage.noSlosTitle')} description={t('observabilityPage.noSlosDescription')} />;
  const actions = (definition: SloDefinition, mobile = false) => canWrite ? <Stack direction={mobile ? 'column' : 'row'} spacing={0.75} wrap>
    <Button size="small" tone="secondary" onClick={() => onEdit(definition)} disabled={Boolean(pendingName)} sx={mobile ? mobileAction : undefined}>{t('observabilityPage.edit')}</Button>
    <Button size="small" tone="danger" onClick={() => onDelete(definition)} disabled={Boolean(pendingName)} sx={mobile ? mobileAction : undefined}>{t('observabilityPage.delete')}</Button>
  </Stack> : null;
  if (isMobile) return <div data-testid="slo-mobile-list"><Stack spacing={1.5}>
    {definitions.map(definition => <Card key={definition.name} padding="small"><Stack spacing={1}>
      <Text variant="bodyStrong">{definition.name}</Text>
      <DetailList dense columns={2} items={[
        { label: t('observabilityPage.metricLabel'), value: definition.metric },
        { label: t('observabilityPage.target'), value: format.percent(definition.target, { maximumFractionDigits: 2 }) },
        { label: t('observabilityPage.windowLabel'), value: t('observabilityPage.windowDaysValue', { days: format.number(definition.windowDays) }) },
        { label: t('observabilityPage.version'), value: format.number(definition.version) }
      ]} />
      {actions(definition, true)}
    </Stack></Card>)}
  </Stack></div>;
  return <DataTable rows={definitions} getRowId={row => row.name} emptyTitle={t('common.noRecords')} density="compact" minWidth={820}
    ariaLabel={t('observabilityPage.sloTitle')} loadingLabel={t('common.loadingData')} columns={[
    { id: 'name', header: t('observabilityPage.nameLabel'), render: row => <Text variant="bodyStrong">{row.name}</Text> },
    { id: 'metric', header: t('observabilityPage.metricLabel'), render: row => row.metric },
    { id: 'target', header: t('observabilityPage.target'), render: row => format.percent(row.target, { maximumFractionDigits: 2 }) },
    { id: 'window', header: t('observabilityPage.windowLabel'), render: row => t('observabilityPage.windowDaysValue', { days: format.number(row.windowDays) }) },
    { id: 'version', header: t('observabilityPage.version'), render: row => format.number(row.version) },
    ...(canWrite ? [{ id: 'actions', header: t('observabilityPage.actions'), render: (row: SloDefinition) => actions(row) }] : [])
  ]} />;
}

export interface AlertListProps {
  alerts: readonly AlertRecord[];
  canWrite: boolean;
  isMobile: boolean;
  silencedFingerprints: readonly string[];
  acknowledgePendingId?: string;
  resolvePendingId?: string;
  onDetails: (alert: AlertRecord) => void;
  onAcknowledge: (alert: AlertRecord) => void;
  onResolve: (alert: AlertRecord) => void;
  onSilence: (alert: AlertRecord) => void;
}

export function AlertList({
  alerts, canWrite, isMobile, silencedFingerprints, acknowledgePendingId, resolvePendingId,
  onDetails, onAcknowledge, onResolve, onSilence
}: AlertListProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const actions = (alert: AlertRecord, mobile = false) => <Stack direction={mobile ? 'column' : 'row'} spacing={0.75} wrap>
    <Button size="small" tone="neutral" onClick={() => onDetails(alert)} sx={mobile ? mobileAction : undefined}>{t('observabilityPage.details')}</Button>
    {canWrite && alert.status !== 'Resolved' ? <>
      <Button size="small" tone="secondary" onClick={() => onAcknowledge(alert)}
        disabled={alert.status === 'Acknowledged' || alert.status === 'Silenced' || Boolean(acknowledgePendingId) || Boolean(resolvePendingId)}
        loading={acknowledgePendingId === alert.id} sx={mobile ? mobileAction : undefined}>{t('observabilityPage.acknowledge')}</Button>
      <Button size="small" tone="primary" onClick={() => onSilence(alert)} disabled={silencedFingerprints.includes(alert.fingerprint) || Boolean(resolvePendingId)}
        sx={mobile ? mobileAction : undefined}>{t('observabilityPage.silence')}</Button>
      <Button size="small" tone="danger" onClick={() => onResolve(alert)} disabled={Boolean(resolvePendingId)} loading={resolvePendingId === alert.id}
        sx={mobile ? mobileAction : undefined}>{t('observabilityPage.resolve')}</Button>
    </> : null}
  </Stack>;
  if (isMobile) return <div data-testid="alerts-mobile-list"><Stack spacing={1.5}>
    {alerts.map(alert => <Card key={alert.id} padding="small"><Stack spacing={1}>
      <Stack direction="row" spacing={1} wrap><StatusChip label={domainLabel(alert.level)} tone={alertTone(alert.status, alert.level)} /><StatusChip label={domainLabel(alert.status)} tone={alertTone(alert.status, alert.level)} /></Stack>
      <Text variant="bodyStrong">{alert.sloName}</Text>
      <Text variant="body">{alert.message}</Text>
      <DetailList dense columns={2} items={[
        { label: t('observabilityPage.owner'), value: alert.owner },
        { label: t('observabilityPage.updatedAt'), value: format.dateTime(alert.updatedAt) },
        { label: t('observabilityPage.tenant'), value: alert.tenantId || t('common.notProvided') },
        { label: t('observabilityPage.service'), value: alert.serviceName || t('common.notProvided') }
      ]} />
      {actions(alert, true)}
    </Stack></Card>)}
  </Stack></div>;
  return <DataTable rows={alerts} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" minWidth={1080}
    ariaLabel={t('observabilityPage.alertsTitle')} loadingLabel={t('common.loadingData')} columns={[
    { id: 'level', header: t('observabilityPage.level'), render: row => <StatusChip label={domainLabel(row.level)} tone={alertTone(row.status, row.level)} /> },
    { id: 'slo', header: t('observabilityPage.slo'), render: row => <Text variant="bodyStrong">{row.sloName}</Text> },
    { id: 'status', header: t('observabilityPage.status'), render: row => <Stack spacing={0.25}><StatusChip label={domainLabel(row.status)} tone={alertTone(row.status, row.level)} /><Text variant="caption">{format.dateTime(row.updatedAt)}</Text></Stack> },
    { id: 'owner', header: t('observabilityPage.owner'), render: row => row.owner },
    { id: 'impact', header: t('observabilityPage.impact'), render: row => row.message },
    { id: 'actions', header: t('observabilityPage.actions'), render: row => actions(row) }
  ]} />;
}

export interface SilenceListProps {
  silences: readonly AlertSilenceRecord[];
  canWrite: boolean;
  isMobile: boolean;
  hasNext?: boolean;
  pendingId?: string;
  onRevoke: (silence: AlertSilenceRecord) => void;
}

export function SilenceList({ silences, canWrite, isMobile, hasNext = false, pendingId, onRevoke }: SilenceListProps) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  const active = silences.filter(silence => isActiveSilence(silence));
  if (!active.length) return <EmptyState title={t(hasNext ? 'observabilityPage.noSilencesLoadedTitle' : 'observabilityPage.noSilencesTitle')}
    description={t(hasNext ? 'observabilityPage.noSilencesLoadedDescription' : 'observabilityPage.noSilencesDescription')} />;
  const revoke = (silence: AlertSilenceRecord, mobile = false) => canWrite ? <Button size="small" tone="danger" onClick={() => onRevoke(silence)}
    disabled={Boolean(pendingId)} loading={pendingId === silence.id} sx={mobile ? mobileAction : undefined}>{t('observabilityPage.revokeSilence')}</Button> : null;
  if (isMobile) return <div data-testid="silences-mobile-list"><Stack spacing={1.5}>
    {active.map(silence => <Card key={silence.id} padding="small"><Stack spacing={1}>
      <Text variant="mono">{silence.fingerprint}</Text>
      <Text variant="body">{silence.reason}</Text>
      <DetailList dense columns={2} items={[
        { label: t('observabilityPage.owner'), value: silence.approvedBy },
        { label: t('observabilityPage.expiresAt'), value: format.dateTime(silence.expiresAt) }
      ]} />
      {revoke(silence, true)}
    </Stack></Card>)}
  </Stack></div>;
  return <DataTable rows={active} getRowId={row => row.id} emptyTitle={t('common.noRecords')} density="compact" minWidth={760}
    ariaLabel={t('observabilityPage.silencesTitle')} loadingLabel={t('common.loadingData')} columns={[
    { id: 'fingerprint', header: t('observabilityPage.fingerprint'), render: row => <Text variant="mono">{row.fingerprint}</Text> },
    { id: 'reason', header: t('observabilityPage.silenceReasonLabel'), render: row => row.reason },
    { id: 'owner', header: t('observabilityPage.owner'), render: row => row.approvedBy },
    { id: 'expires', header: t('observabilityPage.expiresAt'), render: row => format.dateTime(row.expiresAt) },
    ...(canWrite ? [{ id: 'actions', header: t('observabilityPage.actions'), render: (row: AlertSilenceRecord) => revoke(row) }] : [])
  ]} />;
}
