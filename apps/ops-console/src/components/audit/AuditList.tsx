import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DetailList, EmptyState, Stack, Text } from '@regent/ui-shared';
import type { OpsAuditSummary } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useOpsFormatter } from '../../lib/formatting';

export interface AuditListProps {
  rows: readonly OpsAuditSummary[];
  isMobile: boolean;
  updating: boolean;
  hasFilters: boolean;
  onOpen: (auditId: string) => void;
}

export function AuditList({ rows, isMobile, updating, hasFilters, onOpen }: AuditListProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const value = (item: string | null | undefined) => item ?? t('common.notProvided');
  const transition = (row: OpsAuditSummary) => row.before_status || row.after_status
    ? `${domainLabel(row.before_status)} → ${domainLabel(row.after_status)}`
    : t('common.none');
  const detailButton = (row: OpsAuditSummary, mobile = false) => <Button
    tone="neutral"
    size={mobile ? 'medium' : 'small'}
    disabled={updating}
    onClick={() => onOpen(row.id)}
    sx={mobile ? { width: '100%', minHeight: 44 } : undefined}
  >
    {t('auditPage.details')}
  </Button>;

  if (!rows.length) {
    return <EmptyState
      title={hasFilters ? t('auditPage.noMatchesTitle') : t('auditPage.noOperationsTitle')}
      description={hasFilters ? t('auditPage.noMatchesDescription') : t('auditPage.noOperationsDescription')}
      compact
    />;
  }

  if (isMobile) {
    return <div data-testid="audit-mobile-list">
      <Stack spacing={1.5}>
        {rows.map(row => <Card key={row.id} padding="small" sx={{ minWidth: 0 }}>
        <Stack spacing={1.25}>
          <DetailList dense columns={1} items={[
            { label: t('auditPage.time'), value: format.dateTime(row.created_at) },
            { label: t('auditPage.operator'), value: value(row.operator_id), mono: true },
            { label: t('auditPage.action'), value: value(row.action), mono: true },
            { label: t('auditPage.target'), value: value(row.target), mono: true },
            { label: t('auditPage.requestId'), value: value(row.request_id), mono: true },
            { label: t('auditPage.transition'), value: transition(row) },
            { label: t('auditPage.reasonRecorded'), value: row.reason_recorded ? t('common.yes') : t('common.no') }
          ]} />
          {detailButton(row, true)}
        </Stack>
        </Card>)}
      </Stack>
    </div>;
  }

  return <DataTable
    rows={rows}
    getRowId={row => row.id}
    density="compact"
    ariaLabel={t('auditPage.cardTitle')}
    loadingLabel={t('common.loadingData')}
    minWidth={1180}
    columns={[
      { id: 'time', header: t('auditPage.time'), render: row => format.dateTime(row.created_at) },
      { id: 'operator', header: t('auditPage.operator'), render: row => <Text variant="mono" sx={{ overflowWrap: 'anywhere' }}>{value(row.operator_id)}</Text> },
      { id: 'action', header: t('auditPage.action'), render: row => <Text variant="mono" sx={{ overflowWrap: 'anywhere' }}>{value(row.action)}</Text> },
      { id: 'target', header: t('auditPage.target'), render: row => <Text variant="mono" sx={{ overflowWrap: 'anywhere' }}>{value(row.target)}</Text> },
      { id: 'request', header: t('auditPage.requestId'), render: row => <Text variant="mono" sx={{ overflowWrap: 'anywhere' }}>{value(row.request_id)}</Text> },
      { id: 'transition', header: t('auditPage.transition'), render: row => transition(row) },
      { id: 'reason', header: t('auditPage.reasonRecorded'), render: row => row.reason_recorded ? t('common.yes') : t('common.no') },
      { id: 'actions', header: t('auditPage.actions'), align: 'right', render: row => detailButton(row) }
    ]}
  />;
}
