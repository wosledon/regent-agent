import { describe, expect, it } from 'vitest';
import type { OperatorSession } from './api';
import { operationsCapabilities, type OperationsCapability } from './operatorSession';
import {
  canReadOperationsAudit,
  canReadOperationsBackups,
  canReadOperationsObservability,
  canReadOperationsOverview,
  canReadOperationsPlatform,
  canReadOperationsSupport,
  canReadOperationsTenants,
  canWriteOperations,
  canWriteOperationsBackups,
  canWriteOperationsObservability,
  canWriteOperationsPlatform,
  canWriteOperationsSupport,
  canWriteOperationsTenants,
  hasOperationsCapability
} from './operationsPermissions';

const roleCapabilities: Record<string, OperationsCapability[]> = {
  'Ops Viewer': ['ops.session.read', 'tenants.read', 'support.read', 'platform.read', 'observability.read', 'backups.read'],
  TenantAdmin: ['ops.session.read', 'tenants.read', 'tenants.write'],
  SRE: [...operationsCapabilities],
  OperationsAdmin: [...operationsCapabilities],
  SecurityAuditor: ['ops.session.read', 'support.read', 'platform.read', 'observability.read', 'audit.read'],
  BillingAdmin: ['ops.session.read'],
  BreakGlassOperator: ['ops.session.read']
};

function operator(role: string): OperatorSession {
  const capabilities = roleCapabilities[role];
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
    emergency: null
  };
}

describe('Operations permissions', () => {
  it.each([
    ['Ops Viewer', false, false, true, true, true, true, true, true],
    ['TenantAdmin', false, true, true, false, false, false, false, false],
    ['SRE', true, true, true, true, true, true, true, true],
    ['OperationsAdmin', true, true, true, true, true, true, true, true],
    ['SecurityAuditor', true, false, false, true, true, true, false, false],
    ['BillingAdmin', false, false, false, false, false, false, false, false],
    ['BreakGlassOperator', false, false, false, false, false, false, false, false]
  ] as const)('maps %s to the same domain capabilities as the server', (
    role, audit, tenantWrite, tenants, support, platform, observability, backups, overview
  ) => {
    const user = operator(role);
    expect(canReadOperationsAudit(user)).toBe(audit);
    expect(canWriteOperationsTenants(user)).toBe(tenantWrite);
    expect(canReadOperationsTenants(user)).toBe(tenants);
    expect(canReadOperationsSupport(user)).toBe(support);
    expect(canReadOperationsPlatform(user)).toBe(platform);
    expect(canReadOperationsObservability(user)).toBe(observability);
    expect(canReadOperationsBackups(user)).toBe(backups);
    expect(canReadOperationsOverview(user)).toBe(overview);
  });

  it('does not infer one domain write from another', () => {
    const tenantAdmin = operator('TenantAdmin');
    expect(canWriteOperations(tenantAdmin)).toBe(true);
    expect(canWriteOperationsSupport(tenantAdmin)).toBe(false);
    expect(canWriteOperationsBackups(tenantAdmin)).toBe(false);
    expect(canWriteOperationsPlatform(tenantAdmin)).toBe(false);
    expect(canWriteOperationsObservability(tenantAdmin)).toBe(false);
  });

  it('grants BreakGlass writes only after a validated emergency session', () => {
    const emergency = {
      expires_at: new Date(Date.now() + 60_000).toISOString(),
      reason: 'Incident',
      approved_by: ['approver-1', 'approver-2']
    };
    const user: OperatorSession = {
      ...operator('BreakGlassOperator'),
      emergency,
      capabilities: [...operationsCapabilities],
      can_write: true,
      can_read_audit: true
    };
    expect(canWriteOperations(user)).toBe(true);
    expect(canWriteOperationsBackups(user)).toBe(true);
    expect(canReadOperationsAudit(user)).toBe(true);
  });

  it('fails closed for missing, malformed or role-mismatched sessions', () => {
    expect(hasOperationsCapability(null, 'tenants.read')).toBe(false);
    expect(canReadOperationsAudit({ ...operator('SRE'), can_read_audit: false })).toBe(false);
    expect(canReadOperationsAudit({ ...operator('SRE'), capabilities: [] })).toBe(false);
    expect(canReadOperationsAudit({ ...operator('SRE'), roles: ['UnknownRole'] })).toBe(false);
    expect(canWriteOperations({ ...operator('SRE'), can_write: 'true' } as unknown as OperatorSession)).toBe(false);
  });
});
