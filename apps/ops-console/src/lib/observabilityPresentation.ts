import type { ChipTone, Freshness } from '@regent/ui-shared';
import type {
  SloDefinition,
  SloEvaluation,
  SloUpsertRequest
} from './api';

export const observabilityStaleAfterMs = 90_000;

export interface SloDraft {
  name: string;
  metric: string;
  target: string;
  windowDays: string;
  minimumSampleCount: string;
  dimension: 'Global' | 'TenantService';
  tenantId: string;
  serviceName: string;
}

export type SloDraftErrors = Partial<Record<keyof SloDraft, string>>;

export function emptySloDraft(): SloDraft {
  return {
    name: '', metric: '', target: '0.99', windowDays: '30', minimumSampleCount: '5',
    dimension: 'Global', tenantId: '', serviceName: ''
  };
}

export function sloDraft(definition: SloDefinition): SloDraft {
  return {
    name: definition.name,
    metric: definition.metric,
    target: String(definition.target),
    windowDays: String(definition.windowDays),
    minimumSampleCount: String(definition.minimumSampleCount),
    dimension: definition.dimension === 'TenantService' ? 'TenantService' : 'Global',
    tenantId: definition.tenantId ?? '',
    serviceName: definition.serviceName ?? ''
  };
}

export function validateSloDraft(draft: SloDraft): SloDraftErrors {
  const errors: SloDraftErrors = {};
  if (!draft.name.trim()) errors.name = 'nameRequired';
  else if (draft.name.trim().length > 128) errors.name = 'nameTooLong';
  if (!draft.metric.trim()) errors.metric = 'metricRequired';
  else if (draft.metric.trim().length > 128) errors.metric = 'metricTooLong';
  const target = Number(draft.target);
  if (!draft.target.trim() || !Number.isFinite(target) || target < 0 || target > 1) errors.target = 'targetInvalid';
  const windowDays = Number(draft.windowDays);
  if (!Number.isInteger(windowDays) || windowDays < 1 || windowDays > 366) errors.windowDays = 'windowInvalid';
  const minimumSampleCount = Number(draft.minimumSampleCount);
  if (!Number.isInteger(minimumSampleCount) || minimumSampleCount < 1 || minimumSampleCount > 10000) {
    errors.minimumSampleCount = 'minimumSampleCountInvalid';
  }
  if (draft.dimension === 'TenantService') {
    if (!draft.tenantId.trim()) errors.tenantId = 'tenantRequired';
    if (!draft.serviceName.trim()) errors.serviceName = 'serviceRequired';
  }
  return errors;
}

export function sloRequestFromDraft(draft: SloDraft, definition?: SloDefinition): SloUpsertRequest {
  return {
    name: draft.name.trim(),
    metric: draft.metric.trim(),
    target: Number(draft.target),
    windowDays: Number(draft.windowDays),
    minimumSampleCount: Number(draft.minimumSampleCount),
    dimension: draft.dimension,
    tenantId: draft.dimension === 'TenantService' ? draft.tenantId.trim() : null,
    serviceName: draft.dimension === 'TenantService' ? draft.serviceName.trim() : null,
    ...(definition ? { expectedVersion: definition.version } : {})
  };
}

export function timestampFreshness(value: string | null | undefined, now = Date.now()): Freshness {
  if (!value) return 'unknown';
  const timestamp = Date.parse(value);
  if (!Number.isFinite(timestamp)) return 'unknown';
  return now - timestamp > observabilityStaleAfterMs ? 'stale' : 'fresh';
}

export function evaluationStatus(evaluation: SloEvaluation): 'passed' | 'failed' | 'unknown' {
  if (evaluation.passed == null || evaluation.actual == null || evaluation.errorBudgetRemaining == null) return 'unknown';
  if (evaluation.status === 'Unknown' || evaluation.level === 'Unknown') return 'unknown';
  return evaluation.passed ? 'passed' : 'failed';
}

export function evaluationTone(evaluation: SloEvaluation): ChipTone {
  const status = evaluationStatus(evaluation);
  return status === 'passed' ? 'success' : status === 'failed' ? 'error' : 'warning';
}

export function alertTone(status: string, level?: string): ChipTone {
  if (status === 'Resolved') return 'success';
  if (status === 'Acknowledged' || status === 'Silenced') return 'warning';
  return level === 'L3' ? 'error' : level === 'L2' ? 'warning' : 'info';
}

export function isActiveSilence(silence: { revokedAt: string | null; expiresAt: string }, now = Date.now()): boolean {
  return silence.revokedAt == null && Date.parse(silence.expiresAt) > now;
}
