import { useTranslation } from 'react-i18next';
import { Button, DetailList, Stack, Text, type DetailItem } from '@regent/ui-shared';
import { LocalizedErrorState, LocalizedLoadingState } from '../LocalizedStates';
import { OperationsDialog } from '../OperationsDialog';
import {
  getApiErrorRequestId,
  isPermissionDenied,
  type OpsAuditDetail,
  type OpsAuditEvidence
} from '../../lib/api';
import { domainLabelKey, useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';

export interface AuditDetailDialogProps {
  auditId: string;
  detail?: OpsAuditDetail;
  loading: boolean;
  error?: unknown;
  onClose: () => void;
  onRetry: () => void;
}

function evidenceKindLabel(kind: OpsAuditEvidence['kind'], t: ReturnType<typeof useTranslation>['t']): string {
  switch (kind) {
    case 'tenant': return t('auditPage.evidence.kind.tenant');
    case 'grant': return t('auditPage.evidence.kind.grant');
    case 'backup': return t('auditPage.evidence.kind.backup');
    case 'incident': return t('auditPage.evidence.kind.incident');
    case 'observability': return t('auditPage.evidence.kind.observability');
    case 'mutation': return t('auditPage.evidence.kind.mutation');
    case 'unknown': return t('auditPage.evidence.kind.unknown');
  }
}

export function AuditEvidence({ evidence }: { evidence: OpsAuditEvidence }) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const items: DetailItem[] = [];
  const add = (label: string, value: string | number | null | undefined, mono = false) => {
    if (value === null || value === undefined || value === '') return;
    items.push({ label, value, mono });
  };
  const addList = (label: string, values: readonly string[] | null | undefined) => {
    const present = values?.filter(Boolean) ?? [];
    if (present.length) add(label, format.list(present), true);
  };

  switch (evidence.kind) {
    case 'tenant':
      add(t('auditPage.evidence.tenantId'), evidence.tenant_id, true);
      break;
    case 'grant':
      add(t('auditPage.evidence.tenantId'), evidence.tenant_id, true);
      add(t('auditPage.evidence.grantId'), evidence.grant_id, true);
      add(t('auditPage.evidence.scope'), evidence.scope ? domainLabel(evidence.scope) : null);
      add(t('auditPage.evidence.approvalRef'), evidence.approval_ref, true);
      add(t('auditPage.evidence.decision'), evidence.decision ? domainLabel(evidence.decision) : null);
      break;
    case 'backup':
      add(t('auditPage.evidence.tenantId'), evidence.tenant_id, true);
      add(t('auditPage.evidence.profileId'), evidence.profile_id, true);
      add(t('auditPage.evidence.profileVersion'), evidence.profile_version);
      add(t('auditPage.evidence.backupSetId'), evidence.backup_set_id, true);
      add(t('auditPage.evidence.restoreId'), evidence.restore_id, true);
      add(t('auditPage.evidence.scope'), evidence.scope ? domainLabel(evidence.scope) : null);
      addList(t('auditPage.evidence.components'), evidence.components?.map(component => domainLabelKey(component) ? domainLabel(component) : component));
      addList(t('auditPage.evidence.backupIds'), evidence.backup_ids);
      add(t('auditPage.evidence.evidenceSha256'), evidence.evidence_sha256, true);
      add(t('auditPage.evidence.verificationMode'), evidence.verification_mode, true);
      add(t('auditPage.evidence.backupTargetSha256'), evidence.backup_target_sha256, true);
      add(t('auditPage.evidence.reportRef'), evidence.report_ref, true);
      break;
    case 'incident':
      add(t('auditPage.evidence.incidentId'), evidence.incident_id, true);
      add(t('auditPage.evidence.severity'), evidence.severity ? domainLabel(evidence.severity) : null);
      addList(t('auditPage.evidence.evidenceRefs'), evidence.evidence_refs);
      add(t('auditPage.evidence.postmortemRef'), evidence.postmortem_ref, true);
      break;
    case 'observability':
      add(t('auditPage.evidence.tenantId'), evidence.tenant_id, true);
      add(t('auditPage.evidence.alertId'), evidence.alert_id, true);
      add(t('auditPage.evidence.sloName'), evidence.slo_name, true);
      add(t('auditPage.evidence.fingerprint'), evidence.fingerprint, true);
      add(t('auditPage.evidence.serviceName'), evidence.service_name, true);
      add(t('auditPage.evidence.level'), evidence.level ? domainLabel(evidence.level) : null);
      add(t('auditPage.evidence.evidenceRef'), evidence.evidence_ref, true);
      add(t('auditPage.evidence.applicableSilenceId'), evidence.applicable_silence_id, true);
      add(t('auditPage.evidence.subAction'), evidence.sub_action, true);
      break;
    case 'mutation':
      add(t('auditPage.evidence.mutationId'), evidence.mutation_id, true);
      add(t('auditPage.evidence.outcome'), evidence.outcome ? domainLabel(evidence.outcome) : null);
      add(t('auditPage.evidence.stateKind'), evidence.state_kind, true);
      add(t('auditPage.evidence.sourceAuditId'), evidence.source_audit_id, true);
      add(t('auditPage.evidence.sourceAction'), evidence.source_action, true);
      break;
    case 'unknown':
      break;
  }

  return <Stack spacing={1}>
    <Text variant="h3">{t('auditPage.evidenceTitle')}</Text>
    <DetailList dense columns={2} items={[
      { label: t('auditPage.evidenceKind'), value: evidenceKindLabel(evidence.kind, t) },
      ...items
    ]} />
  </Stack>;
}

export function AuditDetailDialog({ auditId, detail, loading, error, onClose, onRetry }: AuditDetailDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const actionStyle = { width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } };
  return <OperationsDialog
    open
    wide
    title={t('auditPage.detailTitle', { id: auditId })}
    description={t('auditPage.limitations')}
    onClose={onClose}
    actions={<>
      <Button tone="neutral" onClick={onClose} sx={actionStyle}>{t('auditPage.close')}</Button>
      {error ? <Button tone="primary" onClick={onRetry} sx={actionStyle}>{t('common.retry')}</Button> : null}
    </>}
  >
    {error ? <LocalizedErrorState
      inline
      stale={Boolean(detail)}
      permissionDenied={isPermissionDenied(error)}
      message={localizedOpsErrorMessage(error, t)}
      requestId={getApiErrorRequestId(error)}
      onRetry={onRetry}
    /> : null}
    {loading ? <LocalizedLoadingState inline /> : null}
    {detail ? <Stack spacing={2}>
      <DetailList dense columns={2} items={[
        { label: t('auditPage.eventId'), value: detail.id, mono: true },
        { label: t('auditPage.time'), value: format.dateTime(detail.created_at) },
        { label: t('auditPage.actor'), value: detail.operator_id ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.action'), value: detail.action ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.target'), value: detail.target ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.tenantId'), value: detail.tenant_id ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.originatingRequestId'), value: detail.request_id ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.reasonRecorded'), value: detail.reason_recorded ? t('common.yes') : t('common.no') },
        { label: t('auditPage.reasonSha256'), value: detail.reason_sha256 ?? t('common.notProvided'), mono: true },
        { label: t('auditPage.beforeStatus'), value: detail.before_status ? domainLabel(detail.before_status) : t('common.notProvided') },
        { label: t('auditPage.afterStatus'), value: detail.after_status ? domainLabel(detail.after_status) : t('common.notProvided') },
        { label: t('auditPage.schemaVersion'), value: format.number(detail.schema_version) }
      ]} />
      <AuditEvidence evidence={detail.evidence} />
    </Stack> : !loading && !error ? <LocalizedErrorState message={t('common.errors.notFound')} /> : null}
  </OperationsDialog>;
}
