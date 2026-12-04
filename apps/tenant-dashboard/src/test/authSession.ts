import type { SessionSummary } from '../app/AuthContext';
import type { TenantSessionSummary } from '../lib/api-client/api';

export function makeSessionSummary(overrides: Partial<SessionSummary> = {}): SessionSummary {
  return {
    email: 'member@example.test',
    displayName: 'Member',
    tenantId: '11111111-1111-1111-1111-111111111111',
    role: 'Member',
    authMethod: 'Password',
    sessionKind: 'Standard',
    restricted: false,
    allowedActions: [],
    capabilities: [],
    effectiveAccess: { canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' },
    ...overrides
  };
}

export function makeTenantSessionSummary(overrides: Partial<TenantSessionSummary> = {}): TenantSessionSummary {
  return {
    email: 'member@example.test',
    display_name: 'Member',
    tenant_id: '11111111-1111-1111-1111-111111111111',
    role: 'Member',
    auth_method: 'Password',
    session_kind: 'Standard',
    restricted: false,
    allowed_actions: [],
    capabilities: [],
    effective_access: { can_read_chat: true, can_read_collaboration: true, collaboration_scope: 'observer' },
    ...overrides
  };
}
