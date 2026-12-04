import type { OpsAuditQuery, OpsAuditSort } from './api';

export interface NormalizedOpsAuditQuery {
  operator: string | null;
  action: string | null;
  target: string | null;
  requestId: string | null;
  tenantId: string | null;
  from: string | null;
  to: string | null;
  sort: OpsAuditSort;
  direction: 'asc' | 'desc';
  limit: number;
  cursor: string | null;
}

const opsAuditSorts: readonly OpsAuditSort[] = ['createdAt', 'operatorId', 'action', 'target', 'id'];

function optionalAuditValue(value: string | undefined): string | null {
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}

export function normalizeOpsAuditQuery(query: OpsAuditQuery = {}): NormalizedOpsAuditQuery {
  const sort = opsAuditSorts.find(value => value.toLowerCase() === query.sort?.trim().toLowerCase()) ?? 'createdAt';
  const direction = query.direction?.trim().toLowerCase() === 'asc' ? 'asc' : 'desc';
  return {
    operator: optionalAuditValue(query.operator)?.toLowerCase() ?? null,
    action: optionalAuditValue(query.action)?.toLowerCase() ?? null,
    target: optionalAuditValue(query.target)?.toLowerCase() ?? null,
    requestId: optionalAuditValue(query.requestId),
    tenantId: optionalAuditValue(query.tenantId),
    from: optionalAuditValue(query.from),
    to: optionalAuditValue(query.to),
    sort,
    direction,
    limit: query.limit ?? 50,
    cursor: optionalAuditValue(query.cursor)
  };
}

export const opsPollingIntervals = {
  status: 30_000,
  incidents: 30_000,
  alerts: 30_000,
  evaluations: 30_000,
  silences: 30_000,
  observability: 60_000,
  elasticsearch: 60_000,
  tenants: 60_000,
  grants: 30_000,
  backups: 60_000
} as const;

const privateRoot = (operatorId: string) => ['ops', operatorId] as const;

export const opsQueryKeys = {
  tenants: (operatorId: string) => [...privateRoot(operatorId), 'tenants'] as const,
  tenantDetail: (operatorId: string, tenantId: string) => [...privateRoot(operatorId), 'tenant-detail', tenantId] as const,
  grants: (operatorId: string) => [...privateRoot(operatorId), 'grants'] as const,
  backups: (operatorId: string) => [...privateRoot(operatorId), 'backups'] as const,
  backupCoverage: (operatorId: string, profileId: string) => [...privateRoot(operatorId), 'backup-coverage', profileId] as const,
  backupJobs: (operatorId: string, profileId: string, cursor?: string) =>
    [...privateRoot(operatorId), 'backup-jobs', profileId, cursor ?? null] as const,
  restoreJobs: (operatorId: string, profileId: string, cursor?: string) =>
    [...privateRoot(operatorId), 'restore-jobs', profileId, cursor ?? null] as const,
  restoreBackupEvidence: (operatorId: string, profileId: string, backupIds: readonly string[]) =>
    [...privateRoot(operatorId), 'restore-backup-evidence', profileId, [...backupIds].sort()] as const,
  audit: (operatorId: string, query: OpsAuditQuery = {}) =>
    [...privateRoot(operatorId), 'audit', normalizeOpsAuditQuery(query)] as const,
  auditDetail: (operatorId: string, auditId: string) =>
    [...privateRoot(operatorId), 'audit-detail', auditId] as const,
  operationalStatus: (operatorId: string) => [...privateRoot(operatorId), 'status'] as const,
  incidents: (operatorId: string) => [...privateRoot(operatorId), 'incidents'] as const,
  incidentDetail: (operatorId: string, incidentId: string) => [...privateRoot(operatorId), 'incident-detail', incidentId] as const,
  observability: (operatorId: string) => [...privateRoot(operatorId), 'observability'] as const,
  elasticsearch: (operatorId: string) => [...privateRoot(operatorId), 'elasticsearch'] as const,
  alerts: (operatorId: string) => [...privateRoot(operatorId), 'alerts'] as const,
  sloDefinitionsPage: (operatorId: string) => [...privateRoot(operatorId), 'slo-definitions-page'] as const,
  sloEvaluationsPage: (operatorId: string) => [...privateRoot(operatorId), 'slo-evaluations-page'] as const,
  alertsPage: (operatorId: string) => [...privateRoot(operatorId), 'alerts-page'] as const,
  alertDetail: (operatorId: string, alertId: string) => [...privateRoot(operatorId), 'alert-detail', alertId] as const,
  silencesPage: (operatorId: string) => [...privateRoot(operatorId), 'silences-page'] as const,
  publicStatus: () => ['public-status'] as const
};
