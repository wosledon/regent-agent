import { describe, expect, expectTypeOf, it } from 'vitest';
import type { OperatorEmergencySession, OperatorSession } from './api';
import { InvalidOperatorSessionError, isOperatorSession, operationsCapabilities, parseOperatorSession, type OperationsCapability } from './operatorSession';

const readOnlyCaps: OperationsCapability[] = ['ops.session.read', 'tenants.read', 'support.read', 'platform.read', 'observability.read', 'backups.read'];
const roleCaps: Record<string, OperationsCapability[]> = {
  SRE: [...operationsCapabilities],
  'Ops Viewer': readOnlyCaps,
  OperationsAdmin: [...operationsCapabilities],
  TenantAdmin: ['ops.session.read', 'tenants.read', 'tenants.write'],
  SecurityAuditor: ['ops.session.read', 'support.read', 'platform.read', 'observability.read', 'audit.read'],
  BillingAdmin: ['ops.session.read'],
  BreakGlassOperator: ['ops.session.read']
};

function sessionFor(role: string, patch: Record<string, unknown> = {}) {
  const capabilities = roleCaps[role] ?? roleCaps.SRE;
  return {
    operator_id: 'operator-42',
    email: 'operator@example.test',
    display_name: 'Demo Operator',
    role,
    auth_method: 'Development',
    session_kind: 'Operator',
    roles: [role],
    can_write: capabilities.some(capability => capability.endsWith('.write') || capability.startsWith('restores.')),
    can_read_audit: capabilities.includes('audit.read'),
    capabilities,
    emergency: null,
    ...patch
  };
}

const validSession = sessionFor('SRE');

describe('Operator session validation', () => {
  it('accepts and copies the complete authoritative payload', () => {
    expect(isOperatorSession(validSession)).toBe(true);
    expect(parseOperatorSession(validSession)).toEqual(validSession);
  });

  it('keeps emergency as a required nullable member of the frontend contract', () => {
    expectTypeOf<OperatorSession['emergency']>().toEqualTypeOf<OperatorEmergencySession | null>();
  });

  it.each(['Operator', 'operator', 'OPERATOR'])('accepts session_kind %s case-insensitively without normalizing it', sessionKind => {
    const session = { ...validSession, session_kind: sessionKind };
    expect(isOperatorSession(session)).toBe(true);
    expect(parseOperatorSession(session).session_kind).toBe(sessionKind);
  });

  it.each(Object.keys(roleCaps))('accepts the exact server-derived capability set for %s', role => {
    const session = sessionFor(role);
    expect(isOperatorSession(session)).toBe(true);
    expect(parseOperatorSession(session)).toEqual(session);
  });

  it.each(['sre', 'Sre', 'operationsadmin', 'Operationsadmin', 'ops viewer', 'OpsViewer', 'tenantadmin', 'securityauditor'])(
    'rejects non-canonical role claim %s',
    role => {
      const malformed = sessionFor(role);
      expect(isOperatorSession(malformed)).toBe(false);
      expect(() => parseOperatorSession(malformed)).toThrow(InvalidOperatorSessionError);
    }
  );

  it('rejects a case-variant role even when an exact canonical role is also present', () => {
    const malformed = {
      ...validSession,
      roles: ['TenantAdmin', 'securityauditor']
    };
    expect(isOperatorSession(malformed)).toBe(false);
    expect(() => parseOperatorSession(malformed)).toThrow(InvalidOperatorSessionError);
  });

  it('unions capabilities across valid roles without normalizing role strings', () => {
    const union = new Set<OperationsCapability>([...roleCaps.TenantAdmin, ...roleCaps.SecurityAuditor]);
    const session = {
      ...validSession,
      role: 'TenantAdmin',
      roles: ['TenantAdmin', 'SecurityAuditor'],
      capabilities: operationsCapabilities.filter(capability => union.has(capability)),
      can_write: true,
      can_read_audit: true
    };
    expect(isOperatorSession(session)).toBe(true);
    expect(parseOperatorSession(session).roles).toEqual(['TenantAdmin', 'SecurityAuditor']);
    expect(session.capabilities).toContain('tenants.write');
    expect(session.capabilities).toContain('audit.read');
    expect(session.capabilities).not.toContain('support.write');
  });

  it('does not infer audit reads from write authority', () => {
    const session = sessionFor('TenantAdmin');
    expect(session.can_write).toBe(true);
    expect(session.can_read_audit).toBe(false);
    expect(isOperatorSession(session)).toBe(true);
  });

  it('grants BreakGlass capabilities only with a valid emergency session', () => {
    const emergency = {
      expires_at: new Date(Date.now() + 60_000).toISOString(),
      reason: 'Security incident',
      approved_by: ['approver-1', 'approver-2']
    };
    const session = sessionFor('BreakGlassOperator', {
      emergency,
      capabilities: [...operationsCapabilities],
      can_write: true,
      can_read_audit: true
    });
    expect(isOperatorSession(session)).toBe(true);
  });

  it.each([
    ['expired', { expires_at: new Date(Date.now() - 1_000).toISOString(), reason: 'Incident', approved_by: ['a', 'b'] }],
    ['self-approved', { expires_at: new Date(Date.now() + 60_000).toISOString(), reason: 'Incident', approved_by: ['operator-42', 'b'] }],
    ['single approval', { expires_at: new Date(Date.now() + 60_000).toISOString(), reason: 'Incident', approved_by: ['a'] }],
    ['duplicate approval', { expires_at: new Date(Date.now() + 60_000).toISOString(), reason: 'Incident', approved_by: ['a', 'a'] }],
    ['year-only expiry', { expires_at: '2099', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['date-only expiry', { expires_at: '2099-01-01', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['timezone-less expiry', { expires_at: '2099-01-01T00:00:00', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['malformed expiry', { expires_at: 'not-a-date', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['invalid calendar date', { expires_at: '2099-02-30T00:00:00Z', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['invalid time', { expires_at: '2099-01-01T24:01:00Z', reason: 'Incident', approved_by: ['a', 'b'] }],
    ['invalid offset', { expires_at: '2099-01-01T00:00:00+25:00', reason: 'Incident', approved_by: ['a', 'b'] }]
  ])('rejects a malformed %s emergency context', (_label, emergency) => {
    expect(isOperatorSession(sessionFor('BreakGlassOperator', { emergency }))).toBe(false);
  });

  it.each([
    '2099-01-01T00:00:00Z',
    '2099-01-01T00:00:00.123456Z',
    '2099-01-01T08:00:00+08:00',
    '2099-01-01T00:00:00-05:30',
    '2099-01-01t00:00:00z'
  ])('accepts an emergency expiry with an explicit RFC3339 timezone: %s', expiresAt => {
    const session = sessionFor('BreakGlassOperator', {
      emergency: { expires_at: expiresAt, reason: 'Incident', approved_by: ['a', 'b'] },
      capabilities: [...operationsCapabilities],
      can_write: true,
      can_read_audit: true
    });
    expect(isOperatorSession(session)).toBe(true);
  });

  it('keeps a role-only BreakGlass session at session-read capability', () => {
    const session = sessionFor('BreakGlassOperator');
    expect(isOperatorSession(session)).toBe(true);
    expect(session.capabilities).toEqual(['ops.session.read']);
    expect(session.can_write).toBe(false);
  });

  it.each([
    ['missing operator_id', { operator_id: '' }],
    ['email', { email: ' ' }],
    ['display_name', { display_name: '' }],
    ['auth_method', { auth_method: '' }],
    ['session kind', { session_kind: 'Tenant' }],
    ['padded session kind', { session_kind: ' Operator ' }],
    ['roles', { roles: [] }],
    ['unknown role', { roles: ['UnknownRole'], can_write: false, can_read_audit: false, capabilities: ['ops.session.read'] }],
    ['mixed unknown role', { roles: ['SRE', 'UnknownRole'] }],
    ['duplicate role', { roles: ['SRE', 'SRE'] }],
    ['case-variant duplicate role', { roles: ['SRE', 'sre'] }],
    ['padded role', { role: ' SRE ' }],
    ['padded roles', { roles: [' SRE '] }],
    ['role consistency', { role: 'Ops Viewer' }],
    ['Ops Viewer write mismatch', { role: 'Ops Viewer', roles: ['Ops Viewer'], capabilities: readOnlyCaps, can_write: true, can_read_audit: false }],
    ['writer flag mismatch', { can_write: false }],
    ['non-array roles', { roles: 'SRE' }],
    ['malformed role entry', { roles: [42] }],
    ['can_write', { can_write: 'true' }],
    ['can_read_audit', { can_read_audit: 'true' }],
    ['audit-reader flag mismatch', { can_read_audit: false }],
    ['capability type', { capabilities: [42] }],
    ['unknown capability', { capabilities: [...operationsCapabilities, 'ops.admin'] }],
    ['missing capability', { capabilities: operationsCapabilities.slice(1) }],
    ['duplicate capability', { capabilities: [...operationsCapabilities, operationsCapabilities[0]] }],
    ['emergency on ordinary role', { emergency: { expires_at: new Date(Date.now() + 60_000).toISOString(), reason: 'Incident', approved_by: ['a', 'b'] } }]
  ])('rejects a malformed %s field', (_field, patch) => {
    const malformed = { ...validSession, ...patch };
    expect(isOperatorSession(malformed)).toBe(false);
    expect(() => parseOperatorSession(malformed)).toThrow(InvalidOperatorSessionError);
  });

  it.each(['operator_id', 'email', 'display_name', 'role', 'auth_method', 'session_kind', 'roles', 'can_write', 'can_read_audit', 'capabilities', 'emergency'])(
    'fails closed when critical field %s is missing',
    field => {
      const malformed = { ...validSession, [field]: undefined };
      expect(isOperatorSession(malformed)).toBe(false);
      expect(() => parseOperatorSession(malformed)).toThrow(InvalidOperatorSessionError);
    }
  );
});
