import type { OpsAuditSummary } from './api';

export const auditCsvColumns = [
  'id',
  'created_at',
  'operator_id',
  'action',
  'target',
  'tenant_id',
  'request_id',
  'before_status',
  'after_status',
  'reason_recorded'
] as const;

export function neutralizeAuditCsvFormula(value: string): string {
  return /^\s*[=+\-@]/.test(value) ? `'${value}` : value;
}

function csvCell(value: string | boolean | null | undefined): string {
  const text = value === null || value === undefined ? '' : String(value);
  const neutralized = neutralizeAuditCsvFormula(text);
  return /[",\r\n]/.test(neutralized) ? `"${neutralized.replace(/"/g, '""')}"` : neutralized;
}

export function buildAuditCsv(rows: readonly OpsAuditSummary[]): string {
  const records = rows.map(row => [
    row.id,
    row.created_at,
    row.operator_id,
    row.action,
    row.target,
    row.tenant_id,
    row.request_id,
    row.before_status,
    row.after_status,
    row.reason_recorded
  ].map(csvCell).join(','));
  return [[...auditCsvColumns].join(','), ...records].join('\r\n') + '\r\n';
}

export function auditCsvFilename(snapshotAt: string): string {
  const snapshot = snapshotAt
    .replace(/[^A-Za-z0-9._-]+/g, '-')
    .replace(/^[-.]+|[-.]+$/g, '') || 'snapshot';
  return `ops-audit-current-page-${snapshot}.csv`;
}
