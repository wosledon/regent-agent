import { describe, expect, it } from 'vitest';
import {
  auditPageSize,
  compareUtcTimestamps,
  isAuditTextFilterLengthValid,
  isAuditTimestampRangeValid,
  normalizeAuditEventId,
  normalizeAuditSearchParams,
  normalizeUtcTimestamp,
  readAuditUrlState,
  toAuditRequestQuery,
  validateAuditFilterDrafts,
  validateAuditTextFilter,
  validateAuditTimestampDrafts
} from './auditQuery';

describe('audit URL state', () => {
  it('uses bounded server-side defaults', () => {
    expect(readAuditUrlState(new URLSearchParams())).toEqual({
      query: { sort: 'createdAt', direction: 'desc', limit: auditPageSize },
      drafts: { operator: '', action: '', target: '', requestId: '', tenantId: '', from: '', to: '' },
      validation: {
        text: {
          values: { operator: null, action: null, target: null, requestId: null, tenantId: null },
          errors: {},
          valid: true
        },
        timestamps: { from: null, to: null, fromInvalid: false, toInvalid: false, rangeInvalid: false, valid: true },
        valid: true
      },
      eventId: null,
      cursor: undefined,
      previousCursors: [],
      page: 1
    });
  });

  it('restores and normalizes every supported list field', () => {
    const params = new URLSearchParams({
      operator: ' Operator-42 ',
      action: ' Tenant.Suspended ',
      target: ' ALPHA ',
      requestId: ' Request-1 ',
      tenantId: ' Tenant-A ',
      from: '2026-11-01T00:00:00Z',
      to: '2026-12-01T00:00:00.123+00:00',
      sort: 'ACTION',
      direction: 'ASC',
      cursor: ' cursor-2 ',
      previous: '',
      page: '99',
      event: 'audit:1'
    });
    params.append('previous', 'cursor-1');

    expect(readAuditUrlState(params)).toEqual({
      query: {
        operator: 'operator-42',
        action: 'tenant.suspended',
        target: 'alpha',
        requestId: 'Request-1',
        tenantId: 'Tenant-A',
        from: '2026-11-01T00:00:00Z',
        to: '2026-12-01T00:00:00.123+00:00',
        sort: 'action',
        direction: 'asc',
        limit: 50,
        cursor: 'cursor-2'
      },
      drafts: {
        operator: ' Operator-42 ',
        action: ' Tenant.Suspended ',
        target: ' ALPHA ',
        requestId: ' Request-1 ',
        tenantId: ' Tenant-A ',
        from: '2026-11-01T00:00:00Z',
        to: '2026-12-01T00:00:00.123+00:00'
      },
      validation: {
        text: {
          values: {
            operator: 'operator-42',
            action: 'tenant.suspended',
            target: 'alpha',
            requestId: 'Request-1',
            tenantId: 'Tenant-A'
          },
          errors: {},
          valid: true
        },
        timestamps: {
          from: '2026-11-01T00:00:00Z',
          to: '2026-12-01T00:00:00.123+00:00',
          fromInvalid: false,
          toInvalid: false,
          rangeInvalid: false,
          valid: true
        },
        valid: true
      },
      eventId: 'audit:1',
      cursor: 'cursor-2',
      previousCursors: ['', 'cursor-1'],
      page: 3
    });
  });

  it('preserves malformed filters as invalid raw state while canonicalizing unrelated URL fields', () => {
    const params = new URLSearchParams({
      operator: 'bad\u0000operator',
      action: 'x'.repeat(201),
      target: 'bad\ntarget',
      requestId: ' ',
      tenantId: 'tenant\u0000id',
      from: '2026-11-01T00:00:00+01:00',
      to: '2026-02-30T00:00:00Z',
      sort: 'secret',
      direction: 'sideways',
      event: 'bad/event'
    });

    const state = readAuditUrlState(params);
    expect(state.query).toEqual({ sort: 'createdAt', direction: 'desc', limit: 50 });
    expect(state.drafts).toEqual({
      operator: 'bad\u0000operator',
      action: 'x'.repeat(201),
      target: 'bad\ntarget',
      requestId: ' ',
      tenantId: 'tenant\u0000id',
      from: '2026-11-01T00:00:00+01:00',
      to: '2026-02-30T00:00:00Z'
    });
    expect(state.validation).toMatchObject({
      text: {
        errors: { operator: 'unsafe', action: 'tooLong', target: 'unsafe', tenantId: 'unsafe' },
        valid: false
      },
      timestamps: { fromInvalid: true, toInvalid: true, rangeInvalid: false, valid: false },
      valid: false
    });
    expect(state.eventId).toBeNull();

    const normalized = normalizeAuditSearchParams(params);
    expect(normalized.get('operator')).toBe('bad\u0000operator');
    expect(normalized.get('action')).toBe('x'.repeat(201));
    expect(normalized.get('target')).toBe('bad\ntarget');
    expect(normalized.get('tenantId')).toBe('tenant\u0000id');
    expect(normalized.get('from')).toBe('2026-11-01T00:00:00+01:00');
    expect(normalized.get('to')).toBe('2026-02-30T00:00:00Z');
    expect(normalized.has('requestId')).toBe(false);
    expect(normalized.has('sort')).toBe(false);
    expect(normalized.has('direction')).toBe(false);
    expect(normalized.has('event')).toBe(false);
  });

  it('rejects inverted or empty UTC ranges without discarding raw boundaries or accepted precision', () => {
    const inverted = new URLSearchParams({
      from: '2026-11-02T00:00:00Z',
      to: '2026-11-01T00:00:00Z'
    });
    const invertedState = readAuditUrlState(inverted);
    expect(invertedState.query.from).toBeUndefined();
    expect(invertedState.query.to).toBeUndefined();
    expect(invertedState.drafts).toMatchObject({ from: '2026-11-02T00:00:00Z', to: '2026-11-01T00:00:00Z' });
    expect(invertedState.validation.timestamps.rangeInvalid).toBe(true);
    expect(invertedState.validation.valid).toBe(false);
    expect(normalizeAuditSearchParams(inverted).get('from')).toBe('2026-11-02T00:00:00Z');
    expect(normalizeAuditSearchParams(inverted).get('to')).toBe('2026-11-01T00:00:00Z');

    const precise = new URLSearchParams({
      from: '2026-11-01T00:00:00.0001Z',
      to: '2026-11-01T00:00:00.0002Z'
    });
    expect(readAuditUrlState(precise).query.from).toBe('2026-11-01T00:00:00.0001Z');
    expect(readAuditUrlState(precise).query.to).toBe('2026-11-01T00:00:00.0002Z');

    const equal = new URLSearchParams({
      from: '2026-11-01T00:00:00.0001Z',
      to: '2026-11-01T00:00:00.0001+00:00'
    });
    const equalState = readAuditUrlState(equal);
    expect(equalState.query.from).toBeUndefined();
    expect(equalState.query.to).toBeUndefined();
    expect(equalState.drafts).toMatchObject({
      from: '2026-11-01T00:00:00.0001Z',
      to: '2026-11-01T00:00:00.0001+00:00'
    });
    expect(equalState.validation.timestamps.rangeInvalid).toBe(true);
    expect(equalState.validation.valid).toBe(false);
  });

  it('compares UTC ranges at 100ns precision and rejects equal boundaries', () => {
    const earlier = '2026-11-01T00:00:00.0000001Z';
    const later = '2026-11-01T00:00:00.0000002+00:00';
    expect(compareUtcTimestamps(earlier, later)).toBe(-1);
    expect(compareUtcTimestamps(later, earlier)).toBe(1);
    expect(compareUtcTimestamps(earlier, '2026-11-01T00:00:00.0000001+00:00')).toBe(0);
    expect(isAuditTimestampRangeValid(earlier, later)).toBe(true);
    expect(isAuditTimestampRangeValid(later, earlier)).toBe(false);
    expect(isAuditTimestampRangeValid(earlier, '2026-11-01T00:00:00.0000001+00:00')).toBe(false);
  });

  it('enforces the backend text-filter length limits', () => {
    expect(isAuditTextFilterLengthValid('operator', 'x'.repeat(200))).toBe(true);
    expect(isAuditTextFilterLengthValid('operator', 'x'.repeat(201))).toBe(false);
    expect(isAuditTextFilterLengthValid('action', 'x'.repeat(200))).toBe(true);
    expect(isAuditTextFilterLengthValid('action', 'x'.repeat(201))).toBe(false);
    expect(isAuditTextFilterLengthValid('target', 'x'.repeat(500))).toBe(true);
    expect(isAuditTextFilterLengthValid('target', 'x'.repeat(501))).toBe(false);
    expect(isAuditTextFilterLengthValid('requestId', 'x'.repeat(200))).toBe(true);
    expect(isAuditTextFilterLengthValid('requestId', 'x'.repeat(201))).toBe(false);
    expect(isAuditTextFilterLengthValid('tenantId', 'x'.repeat(200))).toBe(true);
    expect(isAuditTextFilterLengthValid('tenantId', 'x'.repeat(201))).toBe(false);
  });

  it('shares fail-closed text validation between URL parsing and drafts', () => {
    expect(validateAuditTextFilter('operator', ' SRE ')).toEqual({ value: 'sre', error: null });
    expect(validateAuditTextFilter('requestId', ' Request-1 ')).toEqual({ value: 'Request-1', error: null });
    expect(validateAuditTextFilter('operator', 'x'.repeat(201))).toEqual({ value: null, error: 'tooLong' });
    expect(validateAuditTextFilter('target', 'bad\ntarget')).toEqual({ value: null, error: 'unsafe' });

    const validation = validateAuditFilterDrafts({
      operator: 'active',
      action: 'x'.repeat(201),
      target: '',
      requestId: '',
      tenantId: '',
      from: '',
      to: ''
    });
    expect(validation.valid).toBe(false);
    expect(validation.text.errors.action).toBe('tooLong');
    expect(validation.text.values.operator).toBe('active');
  });

  it('shares atomic timestamp-pair validation between URL parsing and drafts', () => {
    const valid = validateAuditTimestampDrafts({
      from: '2026-11-01T00:00:00.0000001Z',
      to: '2026-11-01T00:00:00.0000002+00:00'
    });
    expect(valid.valid).toBe(true);
    expect(valid.from).toBe('2026-11-01T00:00:00.0000001Z');
    expect(valid.to).toBe('2026-11-01T00:00:00.0000002+00:00');

    const invalid = validateAuditTimestampDrafts({
      from: '2026-11-01T00:00:03Z',
      to: '2026-11-01T00:00:02Z'
    });
    expect(invalid.valid).toBe(false);
    expect(invalid.rangeInvalid).toBe(true);
  });

  it('clears an invalid cursor chain and derives page from previous cursors', () => {
    const invalidCursor = readAuditUrlState(new URLSearchParams({ cursor: 'bad\ncursor', previous: '', page: '2' }));
    expect(invalidCursor.cursor).toBeUndefined();
    expect(invalidCursor.previousCursors).toEqual([]);
    expect(invalidCursor.page).toBe(1);

    const previousOnly = readAuditUrlState(new URLSearchParams({ previous: '' }));
    expect(previousOnly.cursor).toBeUndefined();
    expect(previousOnly.previousCursors).toEqual([]);
    expect(previousOnly.page).toBe(1);
  });

  it('omits server defaults from the request while retaining explicit non-defaults', () => {
    expect(toAuditRequestQuery(readAuditUrlState(new URLSearchParams()).query)).toEqual({});
    expect(toAuditRequestQuery(readAuditUrlState(new URLSearchParams({
      operator: 'SRE', sort: 'target', direction: 'asc', cursor: 'next'
    })).query)).toEqual({ operator: 'sre', sort: 'target', direction: 'asc', cursor: 'next' });
  });

  it('canonicalizes known URL fields while preserving unrelated parameters', () => {
    const params = new URLSearchParams({
      operator: ' SRE ', sort: 'CREATEDAT', direction: 'DESC', page: '9', event: 'bad event', utm: 'keep'
    });
    const normalized = normalizeAuditSearchParams(params);
    expect(normalized.get('operator')).toBe('sre');
    expect(normalized.has('sort')).toBe(false);
    expect(normalized.has('direction')).toBe(false);
    expect(normalized.get('page')).toBe('1');
    expect(normalized.has('event')).toBe(false);
    expect(normalized.get('utm')).toBe('keep');
  });

  it('validates UTC calendar values and safe event identifiers', () => {
    expect(normalizeUtcTimestamp('2024-02-29T23:59:59.1234567Z')).toBe('2024-02-29T23:59:59.1234567Z');
    expect(normalizeUtcTimestamp('2026-02-29T00:00:00Z')).toBeNull();
    expect(normalizeUtcTimestamp('2026-11-25T10:00:00')).toBeNull();
    expect(normalizeAuditEventId('audit:tenant-alpha')).toBe('audit:tenant-alpha');
    expect(normalizeAuditEventId(' audit-1 ')).toBe('audit-1');
    expect(normalizeAuditEventId('bad/event')).toBeNull();
    expect(normalizeAuditEventId('.')).toBeNull();
    expect(normalizeAuditEventId('..')).toBeNull();
    expect(normalizeAuditEventId(' . ')).toBeNull();
  });
});
