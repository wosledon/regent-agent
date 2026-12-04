import type { OpsAuditQuery, OpsAuditSort } from './api';

export const auditPageSize = 50;
export const defaultAuditSort: OpsAuditSort = 'createdAt';
export const defaultAuditDirection = 'desc' as const;
export const auditTextFilterFields = ['operator', 'action', 'target', 'requestId', 'tenantId'] as const;
export type AuditTextFilterField = typeof auditTextFilterFields[number];

export const auditTextFilterLimits = {
  operator: 200,
  action: 200,
  target: 500,
  requestId: 200,
  tenantId: 200
} as const satisfies Record<AuditTextFilterField, number>;

export interface AuditFilterDrafts {
  operator: string;
  action: string;
  target: string;
  requestId: string;
  tenantId: string;
  from: string;
  to: string;
}

export type AuditTextFilterError = 'tooLong' | 'unsafe';

export interface AuditTextFilterResult {
  value: string | null;
  error: AuditTextFilterError | null;
}

export interface AuditTextFilterValidation {
  values: Record<AuditTextFilterField, string | null>;
  errors: Partial<Record<AuditTextFilterField, AuditTextFilterError>>;
  valid: boolean;
}

export interface AuditTimestampValidation {
  from: string | null;
  to: string | null;
  fromInvalid: boolean;
  toInvalid: boolean;
  rangeInvalid: boolean;
  valid: boolean;
}

export interface AuditFilterValidation {
  text: AuditTextFilterValidation;
  timestamps: AuditTimestampValidation;
  valid: boolean;
}

const auditSorts: readonly OpsAuditSort[] = ['createdAt', 'operatorId', 'action', 'target', 'id'];
const utcTimestampPattern = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,7}))?(?:Z|\+00:00)$/;
const caseInsensitiveTextFilters: ReadonlySet<AuditTextFilterField> = new Set(['operator', 'action', 'target']);

function hasUnsafeControlCharacters(value: string): boolean {
  for (const character of value) {
    const code = character.charCodeAt(0);
    if (code <= 0x1f || (code >= 0x7f && code <= 0x9f) || code === 0x2028 || code === 0x2029) return true;
  }
  return false;
}

export function isAuditTextFilterLengthValid(field: AuditTextFilterField, value: string): boolean {
  return value.length <= auditTextFilterLimits[field];
}

export function validateAuditTextFilter(field: AuditTextFilterField, value: string): AuditTextFilterResult {
  if (!isAuditTextFilterLengthValid(field, value)) return { value: null, error: 'tooLong' };
  if (hasUnsafeControlCharacters(value)) return { value: null, error: 'unsafe' };
  const trimmed = value.trim();
  if (!trimmed) return { value: null, error: null };
  return { value: caseInsensitiveTextFilters.has(field) ? trimmed.toLowerCase() : trimmed, error: null };
}

export function validateAuditTextFilterDrafts(
  drafts: Pick<AuditFilterDrafts, AuditTextFilterField>
): AuditTextFilterValidation {
  const values: Record<AuditTextFilterField, string | null> = {
    operator: null,
    action: null,
    target: null,
    requestId: null,
    tenantId: null
  };
  const errors: Partial<Record<AuditTextFilterField, AuditTextFilterError>> = {};
  for (const field of auditTextFilterFields) {
    const result = validateAuditTextFilter(field, drafts[field]);
    values[field] = result.value;
    if (result.error) errors[field] = result.error;
  }
  return { values, errors, valid: Object.keys(errors).length === 0 };
}

export interface AuditUrlState {
  query: OpsAuditQuery;
  drafts: AuditFilterDrafts;
  validation: AuditFilterValidation;
  eventId: string | null;
  cursor?: string;
  previousCursors: string[];
  page: number;
}

function optionalValue(value: string | null, maximumLength: number): string | null {
  if (value === null) return null;
  const trimmed = value.trim();
  if (!trimmed || trimmed.length > maximumLength || hasUnsafeControlCharacters(trimmed)) return null;
  return trimmed;
}

function cursorValue(value: string | null): string | null {
  return optionalValue(value, 8192);
}

export function normalizeAuditEventId(value: string | null): string | null {
  const candidate = optionalValue(value, 256);
  if (!candidate || candidate === '.' || candidate === '..' || /[\s/\\?#]/.test(candidate)) return null;
  return candidate;
}

export function normalizeUtcTimestamp(value: string | null): string | null {
  if (value === null || value.length > 40 || hasUnsafeControlCharacters(value)) return null;
  const candidate = value.trim();
  const match = candidate?.match(utcTimestampPattern);
  if (!candidate || !match) return null;
  const [, yearText, monthText, dayText, hourText, minuteText, secondText] = match;
  const year = Number(yearText);
  const month = Number(monthText);
  const day = Number(dayText);
  const hour = Number(hourText);
  const minute = Number(minuteText);
  const second = Number(secondText);
  if (year < 1 || month < 1 || month > 12 || day < 1 || day > 31 || hour > 23 || minute > 59 || second > 59) return null;
  const parsed = new Date(0);
  parsed.setUTCFullYear(year, month - 1, day);
  parsed.setUTCHours(hour, minute, second, 0);
  if (parsed.getUTCFullYear() !== year || parsed.getUTCMonth() !== month - 1 || parsed.getUTCDate() !== day) return null;
  return candidate;
}

function utcTimestampTicks(value: string): bigint {
  const match = utcTimestampPattern.exec(value)!;
  const [, yearText, monthText, dayText, hourText, minuteText, secondText, fraction = ''] = match;
  const parsed = new Date(0);
  parsed.setUTCFullYear(Number(yearText), Number(monthText) - 1, Number(dayText));
  parsed.setUTCHours(Number(hourText), Number(minuteText), Number(secondText), 0);
  return BigInt(parsed.getTime()) * 10_000n + BigInt(fraction.padEnd(7, '0'));
}

export function compareUtcTimestamps(left: string | null, right: string | null): number | null {
  const normalizedLeft = normalizeUtcTimestamp(left);
  const normalizedRight = normalizeUtcTimestamp(right);
  if (!normalizedLeft || !normalizedRight) return null;
  const leftTicks = utcTimestampTicks(normalizedLeft);
  const rightTicks = utcTimestampTicks(normalizedRight);
  return leftTicks < rightTicks ? -1 : leftTicks > rightTicks ? 1 : 0;
}

export function validateAuditTimestampDrafts(
  drafts: Pick<AuditFilterDrafts, 'from' | 'to'>
): AuditTimestampValidation {
  const from = normalizeUtcTimestamp(drafts.from);
  const to = normalizeUtcTimestamp(drafts.to);
  const fromInvalid = drafts.from.length > 0 && from === null;
  const toInvalid = drafts.to.length > 0 && to === null;
  const comparison = from && to ? compareUtcTimestamps(from, to) : null;
  const rangeInvalid = comparison !== null && comparison >= 0;
  return {
    from,
    to,
    fromInvalid,
    toInvalid,
    rangeInvalid,
    valid: !fromInvalid && !toInvalid && !rangeInvalid
  };
}

export function validateAuditFilterDrafts(drafts: AuditFilterDrafts): AuditFilterValidation {
  const text = validateAuditTextFilterDrafts(drafts);
  const timestamps = validateAuditTimestampDrafts(drafts);
  return { text, timestamps, valid: text.valid && timestamps.valid };
}

export function isAuditTimestampRangeValid(from: string | null, to: string | null): boolean {
  return validateAuditTimestampDrafts({ from: from ?? '', to: to ?? '' }).valid;
}

function normalizeSort(value: string | null): OpsAuditSort {
  return auditSorts.find(sort => sort.toLowerCase() === value?.trim().toLowerCase()) ?? defaultAuditSort;
}

function normalizeDirection(value: string | null): 'asc' | 'desc' {
  return value?.trim().toLowerCase() === 'asc' ? 'asc' : defaultAuditDirection;
}

export function readAuditUrlState(params: URLSearchParams): AuditUrlState {
  const drafts: AuditFilterDrafts = {
    operator: params.get('operator') ?? '',
    action: params.get('action') ?? '',
    target: params.get('target') ?? '',
    requestId: params.get('requestId') ?? '',
    tenantId: params.get('tenantId') ?? '',
    from: params.get('from') ?? '',
    to: params.get('to') ?? ''
  };
  const validation = validateAuditFilterDrafts(drafts);
  const rawCursor = cursorValue(params.get('cursor'));
  const rawPrevious = params.getAll('previous');
  const previousValid = rawPrevious.every(value => value === '' || cursorValue(value) !== null);
  let previousCursors = previousValid
    ? rawPrevious.map(value => value === '' ? '' : cursorValue(value)!)
    : [];
  if ((params.has('cursor') && !rawCursor) || (!rawCursor && previousCursors.length > 0)) previousCursors = [];
  const cursor = rawCursor ?? undefined;
  const sort = normalizeSort(params.get('sort'));
  const direction = normalizeDirection(params.get('direction'));
  const query: OpsAuditQuery = { sort, direction, limit: auditPageSize };

  if (validation.valid) {
    const { operator, action, target, requestId, tenantId } = validation.text.values;
    const { from, to } = validation.timestamps;
    if (operator) query.operator = operator;
    if (action) query.action = action;
    if (target) query.target = target;
    if (requestId) query.requestId = requestId;
    if (tenantId) query.tenantId = tenantId;
    if (from) query.from = from;
    if (to) query.to = to;
  }
  if (cursor) query.cursor = cursor;

  return {
    query,
    drafts,
    validation,
    eventId: normalizeAuditEventId(params.get('event')),
    cursor,
    previousCursors,
    page: previousCursors.length + 1
  };
}

export function toAuditRequestQuery(query: OpsAuditQuery): OpsAuditQuery {
  return {
    ...(query.operator ? { operator: query.operator } : {}),
    ...(query.action ? { action: query.action } : {}),
    ...(query.target ? { target: query.target } : {}),
    ...(query.requestId ? { requestId: query.requestId } : {}),
    ...(query.tenantId ? { tenantId: query.tenantId } : {}),
    ...(query.from ? { from: query.from } : {}),
    ...(query.to ? { to: query.to } : {}),
    ...(query.sort && query.sort !== defaultAuditSort ? { sort: query.sort } : {}),
    ...(query.direction && query.direction !== defaultAuditDirection ? { direction: query.direction } : {}),
    ...(query.limit !== undefined && query.limit !== auditPageSize ? { limit: query.limit } : {}),
    ...(query.cursor ? { cursor: query.cursor } : {})
  };
}

export function normalizeAuditSearchParams(params: URLSearchParams): URLSearchParams {
  const state = readAuditUrlState(params);
  const next = new URLSearchParams(params);
  const { errors, values: textValues } = state.validation.text;
  const timestamps = state.validation.timestamps;
  const preserveTimestampDrafts = timestamps.fromInvalid || timestamps.toInvalid || timestamps.rangeInvalid;
  const values: Record<string, string | null> = {
    operator: errors.operator ? state.drafts.operator : textValues.operator,
    action: errors.action ? state.drafts.action : textValues.action,
    target: errors.target ? state.drafts.target : textValues.target,
    requestId: errors.requestId ? state.drafts.requestId : textValues.requestId,
    tenantId: errors.tenantId ? state.drafts.tenantId : textValues.tenantId,
    from: preserveTimestampDrafts ? state.drafts.from : timestamps.from,
    to: preserveTimestampDrafts ? state.drafts.to : timestamps.to,
    sort: state.query.sort === defaultAuditSort ? null : state.query.sort ?? null,
    direction: state.query.direction === defaultAuditDirection ? null : state.query.direction ?? null,
    cursor: state.cursor ?? null,
    event: state.eventId
  };
  for (const [key, value] of Object.entries(values)) {
    if (value) next.set(key, value);
    else next.delete(key);
  }
  next.delete('previous');
  state.previousCursors.forEach(value => next.append('previous', value));
  next.set('page', String(state.page));
  next.delete('limit');
  return next;
}
