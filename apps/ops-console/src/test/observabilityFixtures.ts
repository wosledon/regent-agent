import type {
  AlertHistoryEntry, AlertPage, AlertRecord, AlertSilencePage, ObservabilityProfile,
  SloDefinitionPage, SloEvaluationSnapshot
} from '../lib/api';
import { statusTimestamp } from './statusFixtures';

export function observabilityProfile(): ObservabilityProfile {
  return { mode: 'local', serviceName: 'regent-agent', elasticEnabled: false, metricIntervalSeconds: 15 };
}

export function alertRecord(overrides: Partial<AlertRecord> = {}): AlertRecord {
  return {
    id: 'alert-1',
    tenantId: 'tenant-a',
    serviceName: 'regent-agent',
    sloName: 'api_availability',
    fingerprint: 'fp-1',
    level: 'L2',
    status: 'Firing',
    message: 'Error budget burning',
    runbook: 'observability://runbook/api_availability',
    traceId: 'trace-1',
    owner: 'SRE',
    createdAt: statusTimestamp(-600),
    updatedAt: statusTimestamp(-30),
    acknowledgedAt: null,
    resolvedAt: null,
    acknowledgedBy: null,
    resolution: null,
    resolvedBy: null,
    sloVersion: 3,
    recoveryObserved: false,
    revision: 1,
    history: [{
      at: statusTimestamp(-600), actor: 'system', action: 'firing', status: 'Firing',
      message: 'Error budget burning', request_id: 'request-alert-1', sub_action: null, silence_id: null
    }],
    ...overrides
  };
}

export function alertHistoryEntries(): AlertHistoryEntry[] {
  return [
    { at: statusTimestamp(-900), actor: 'system', action: 'created', status: 'Firing', sub_action: 'system_alert_created' },
    { at: statusTimestamp(-800), actor: 'operator-1', action: 'acknowledged', status: 'Acknowledged', sub_action: null },
    { at: statusTimestamp(-700), actor: 'operator-1', action: 'silence_created', status: 'Silenced', sub_action: null },
    { at: statusTimestamp(-600), actor: 'system', action: 'silenced', status: 'Silenced', sub_action: 'system_alert_silenced' },
    { at: statusTimestamp(-500), actor: 'operator-1', action: 'silence_revoked', status: 'Firing', sub_action: null },
    { at: statusTimestamp(-400), actor: 'system', action: 'unsilenced', status: 'Firing', sub_action: 'system_alert_firing' },
    { at: statusTimestamp(-300), actor: 'system', action: 'updated', status: 'Firing', sub_action: 'system_alert_updated' },
    { at: statusTimestamp(-200), actor: 'operator-1', action: 'resolved', status: 'Resolved', sub_action: null },
    { at: statusTimestamp(-100), actor: 'system', action: 'resolved', status: 'Resolved', sub_action: 'system_auto_resolved' }
  ];
}

export function alertPage(items: AlertRecord[] = [alertRecord()]): AlertPage {
  return { items, next_cursor: null, snapshot_at: statusTimestamp(), matched_total: items.length, truncated: false };
}

export function evaluationSnapshot(): SloEvaluationSnapshot {
  return {
    items: [{
      name: 'api_availability', actual: 0.999, target: 0.99, passed: true, errorBudgetRemaining: 0.5,
      level: 'L1', alertId: null, evaluated_at: statusTimestamp(-10), id: 'eval-1', fingerprint: 'fp-1',
      dimension: 'Global', tenantId: '', serviceName: '', status: 'Healthy', sampleCount: 20,
      minimumSampleCount: 5, windowSatisfied: true, alertStatus: null, alertSynchronized: true
    }],
    next_cursor: null,
    snapshot_at: statusTimestamp(),
    matched_total: 1,
    truncated: false
  };
}

export function sloDefinitionPage(): SloDefinitionPage {
  return {
    items: [{
      name: 'api_availability', metric: 'api.success', target: 0.99, windowDays: 30,
      minimumSampleCount: 5, dimension: 'Global', tenantId: null, serviceName: null,
      version: 3, deleted: false, deletedAt: null
    }],
    next_cursor: null,
    snapshot_at: statusTimestamp(),
    matched_total: 1,
    truncated: false
  };
}

export function silencePage(): AlertSilencePage {
  return {
    items: [{
      id: 'silence-1', fingerprint: 'fp-2', reason: 'Scheduled maintenance', approvedBy: 'operator-1',
      expiresAt: statusTimestamp(3600), createdAt: statusTimestamp(-60), revokedAt: null, revokedBy: null, revision: 1
    }],
    next_cursor: null,
    snapshot_at: statusTimestamp(),
    matched_total: 1,
    truncated: false
  };
}
