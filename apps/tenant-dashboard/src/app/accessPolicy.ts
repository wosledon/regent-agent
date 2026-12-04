import {
  hasValidSessionCore,
  hasValidSessionRestriction,
  isRestrictedSessionKind,
  isValidSessionSummary,
  type SessionSummary
} from './AuthContext';

export type TenantSection =
  | 'dashboard'
  | 'projects'
  | 'projectsWrite'
  | 'butler'
  | 'organization'
  | 'organizationManage'
  | 'workflows'
  | 'recruitment'
  | 'performance'
  | 'performanceActions'
  | 'models'
  | 'budget'
  | 'runtimePolicy'
  | 'billing'
  | 'knowledge'
  | 'journal'
  | 'agentGovernance'
  | 'evaluations'
  | 'governance'
  | 'approvalDetail'
  | 'actionCenter'
  | 'notifications'
  | 'security'
  | 'incidents'
  | 'lifecycle'
  | 'compliance'
  | 'development'
  | 'settings';

export interface TenantAccessSnapshot {
  authenticated: boolean;
  restricted: boolean;
  sessionDataValid: boolean;
  capabilityDataValid: boolean;
  capabilities: readonly string[];
  allowedActions: readonly string[];
  role: string;
  sessionKind: string;
  owner: boolean;
  primaryOwner: boolean;
  coOwner: boolean;
  privileged: boolean;
  audit: boolean;
}

// Empty arrays are intentional: the corresponding page APIs require only an
// authenticated tenant member. Write controls are gated by the predicates below.
export const tenantSectionRequirements = {
  dashboard: ['dashboard.read'],
  projects: [],
  projectsWrite: [],
  butler: [],
  organization: ['employees.read'],
  organizationManage: ['employees.read'],
  workflows: [],
  recruitment: [],
  performance: [],
  performanceActions: [],
  models: [],
  budget: [],
  runtimePolicy: [],
  billing: [],
  knowledge: [],
  journal: ['dashboard.read'],
  agentGovernance: [],
  evaluations: [],
  governance: ['dashboard.read'],
  approvalDetail: [],
  actionCenter: ['dashboard.read'],
  notifications: [],
  security: [],
  incidents: [],
  lifecycle: [],
  compliance: [],
  development: [],
  settings: []
} as const satisfies Readonly<Record<TenantSection, readonly string[]>>;

const primaryOwnerSections: ReadonlySet<TenantSection> = new Set(['billing']);

function normalizeCapabilities(value: unknown): { valid: boolean; capabilities: string[] } {
  if (!Array.isArray(value)) return { valid: false, capabilities: [] };
  const capabilities: string[] = [];
  const seen = new Set<string>();
  let valid = true;
  for (const entry of value) {
    if (typeof entry !== 'string' || entry.trim().length === 0) {
      valid = false;
      continue;
    }
    const comparisonKey = entry.toLowerCase();
    if (!seen.has(comparisonKey)) {
      seen.add(comparisonKey);
      capabilities.push(entry);
    }
  }
  return { valid, capabilities };
}

function hasCapability(access: TenantAccessSnapshot, capability: string): boolean {
  if (!access.capabilityDataValid) return false;
  const comparisonKey = capability.toLowerCase();
  return access.capabilities.some(entry => entry.toLowerCase() === comparisonKey);
}

function hasApprovalPrefix(access: TenantAccessSnapshot): boolean {
  // Backend uses StartsWith("approval.", OrdinalIgnoreCase) on the raw value:
  // leading whitespace fails, while trailing whitespace still matches the prefix.
  return access.capabilityDataValid && access.capabilities.some(entry =>
    entry.toLowerCase().startsWith('approval.'));
}

function canUseStandardCapabilities(access: TenantAccessSnapshot): boolean {
  return access.authenticated && !access.restricted && access.sessionDataValid && access.capabilityDataValid;
}

export function isPrimaryOwner(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access) && access.role === 'Owner';
}

export function isOwnerRole(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access) && (access.role === 'Owner' || access.role === 'CoOwner');
}

export function canWriteTenant(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access) && (isOwnerRole(access) || hasCapability(access, 'tenant.write'));
}

const approvalCapabilityByAction: ReadonlyMap<string, string> = new Map([
  ['employee.offboard', 'approval.employee.offboard'],
  ['employee.terminate', 'approval.employee.terminate'],
  ['hiring.hire', 'approval.hiring.hire'],
  ['hiring.rehire', 'approval.hiring.rehire']
]);

export function canDecideApproval(access: TenantAccessSnapshot, actionType: string): boolean {
  if (!canUseStandardCapabilities(access)) return false;
  if (isOwnerRole(access)) return true;
  const requiredCapability = approvalCapabilityByAction.get(actionType);
  return requiredCapability ? hasCapability(access, requiredCapability) : hasApprovalPrefix(access);
}

export function canManageMemory(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access) && isOwnerRole(access);
}

export function canActivateRestrictedTools(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access)
    && (isOwnerRole(access) || hasCapability(access, 'tools.restricted.activate'));
}

export function canRestoreSso(access: TenantAccessSnapshot): boolean {
  return access.authenticated
    && access.restricted
    && access.sessionDataValid
    && (access.role === 'Owner' || access.role === 'CoOwner')
    && access.allowedActions.includes('sso.restore');
}

export function canReadEmployees(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access)
    && (isOwnerRole(access) || hasCapability(access, 'employees.read'));
}

export function canReadChat(session: SessionSummary | null): boolean {
  const access = getTenantAccess(session);
  return access.sessionDataValid && !access.restricted && session?.effectiveAccess.canReadChat === true;
}

export function canReadCollaboration(session: SessionSummary | null): boolean {
  const access = getTenantAccess(session);
  return access.sessionDataValid && !access.restricted && session?.effectiveAccess.canReadCollaboration === true;
}

export function canReadButlerReports(access: TenantAccessSnapshot): boolean {
  return canUseStandardCapabilities(access) && (isOwnerRole(access) || hasCapability(access, 'reports.read'));
}

export function getTenantAccess(session: SessionSummary | null): TenantAccessSnapshot {
  if (!session) {
    return {
      authenticated: false, restricted: false, sessionDataValid: false, capabilityDataValid: false,
      capabilities: [], allowedActions: [], role: '', sessionKind: '', owner: false, primaryOwner: false,
      coOwner: false, privileged: false, audit: false
    };
  }
  const coreValid = hasValidSessionCore(session);
  const restrictionDataValid = hasValidSessionRestriction(session);
  const restricted = session.restricted === true || isRestrictedSessionKind(session.sessionKind);
  const normalized = normalizeCapabilities(session.capabilities);
  const capabilitySet = new Set(normalized.capabilities.map(capability => capability.toLowerCase()));
  const role = coreValid ? session.role : '';
  const sessionKind = coreValid ? session.sessionKind : '';
  const sessionDataValid = restricted ? coreValid && restrictionDataValid : isValidSessionSummary(session);
  const standard = !restricted && sessionDataValid;
  const primaryOwner = standard && role === 'Owner';
  const coOwner = standard && role === 'CoOwner';
  const owner = primaryOwner || coOwner;
  return {
    authenticated: true,
    restricted,
    sessionDataValid,
    capabilityDataValid: normalized.valid,
    capabilities: normalized.capabilities,
    allowedActions: restrictionDataValid ? session.allowedActions : [],
    role,
    sessionKind,
    owner,
    primaryOwner,
    coOwner,
    privileged: standard && (owner || capabilitySet.has('tenant.write')),
    audit: standard && (owner || capabilitySet.has('audit.read'))
  };
}

export function canAccessTenantSection(access: TenantAccessSnapshot, section: TenantSection): boolean {
  if (!access.authenticated || !access.sessionDataValid) return false;
  // Recovery remains reachable even when capability data is unusable; no other
  // section or action receives a bypass from a restricted session.
  if (access.restricted) return section === 'settings';
  if (!access.capabilityDataValid) return false;
  if (primaryOwnerSections.has(section)) return isPrimaryOwner(access);
  const requirements = tenantSectionRequirements[section];
  if (requirements.length === 0) return true;
  if (isOwnerRole(access)) return true;
  return requirements.some(capability => hasCapability(access, capability));
}
