import { describe, expect, it } from 'vitest';
import type { OperatorSession } from '../lib/api';
import { operationsCapabilities, type OperationsCapability } from '../lib/operatorSession';
import { buildOperationsNavigation } from './navigation';

const translate = (key: string) => key;
const roleCapabilities: Record<string, OperationsCapability[]> = {
  'Ops Viewer': ['ops.session.read', 'tenants.read', 'support.read', 'platform.read', 'observability.read', 'backups.read'],
  TenantAdmin: ['ops.session.read', 'tenants.read', 'tenants.write'],
  SRE: [...operationsCapabilities],
  SecurityAuditor: ['ops.session.read', 'support.read', 'platform.read', 'observability.read', 'audit.read'],
  BillingAdmin: ['ops.session.read'],
  BreakGlassOperator: ['ops.session.read']
};

function user(role: string): OperatorSession {
  const capabilities = roleCapabilities[role];
  return {
    operator_id: 'operator-42', email: 'operator@example.test', display_name: 'Demo Operator', role,
    auth_method: 'Development', session_kind: 'Operator', roles: [role], capabilities,
    can_write: capabilities.some(capability => capability.endsWith('.write') || capability.startsWith('restores.')),
    can_read_audit: capabilities.includes('audit.read'), emergency: null
  };
}

function keys(role: string) {
  return buildOperationsNavigation({ translate, user: user(role) })
    .flatMap(group => group.items)
    .map(item => item.key);
}

describe('Operations navigation', () => {
  it('shows every current read domain to Ops Viewer but not audit', () => {
    expect(keys('Ops Viewer')).toEqual(['overview', 'tenants', 'support', 'backups', 'observability', 'platform', 'status']);
  });

  it('limits TenantAdmin navigation to tenant account access', () => {
    expect(keys('TenantAdmin')).toEqual(['tenants', 'status']);
  });

  it('shows investigation domains and audit to SecurityAuditor without tenant or backup access', () => {
    expect(keys('SecurityAuditor')).toEqual(['support', 'observability', 'audit', 'platform', 'status']);
  });

  it('gives SRE all current navigation entries', () => {
    expect(keys('SRE')).toEqual(['overview', 'tenants', 'support', 'backups', 'observability', 'audit', 'platform', 'status']);
  });

  it('does not expose current Ops data navigation to BillingAdmin or a role-only BreakGlass session', () => {
    expect(keys('BillingAdmin')).toEqual(['status']);
    expect(keys('BreakGlassOperator')).toEqual(['status']);
  });

  it('fails closed without a validated session', () => {
    expect(buildOperationsNavigation({ translate, user: null }).flatMap(group => group.items).map(item => item.key))
      .toEqual(['status']);
  });
});
