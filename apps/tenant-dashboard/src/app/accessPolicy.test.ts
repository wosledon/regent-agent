import { describe, expect, it } from 'vitest';
import {
  hasValidSessionCore,
  hasValidSessionRestriction,
  isRestrictedSessionKind,
  isValidAllowedActions,
  isValidEffectiveAccess,
  isValidSessionSummary,
  type SessionSummary
} from './AuthContext';
import {
  canAccessTenantSection,
  canActivateRestrictedTools,
  canDecideApproval,
  canManageMemory,
  canReadButlerReports,
  canReadChat,
  canReadCollaboration,
  canReadEmployees,
  canRestoreSso,
  canWriteTenant,
  getTenantAccess,
  isOwnerRole,
  isPrimaryOwner,
  tenantSectionRequirements,
  type TenantSection
} from './accessPolicy';
import { buildTenantNavigation } from './navigation';
import { makeSessionSummary } from '../test/authSession';

const allSections = Object.keys(tenantSectionRequirements) as TenantSection[];

const mixedCapabilities = [
  ' Dashboard.Read ',
  'PROJECTS.READ',
  'projects.read',
  'Employees.Read',
  'Reports.Read',
  'Models.Read',
  'Budget.Read',
  'Memory.Read',
  'Journal.Read',
  'Action_Center.Read',
  'Escalations.Read',
  'Incident.Read',
  'Audit.Read',
  'Performance.Review.Read',
  'Self.Manage',
  'Tenant.Manage',
  'Future.Capability',
  'future.capability'
];

const memberReadableSections: TenantSection[] = [
  'projects', 'projectsWrite', 'butler', 'workflows', 'recruitment', 'performance',
  'performanceActions', 'models', 'budget', 'runtimePolicy', 'knowledge', 'agentGovernance',
  'evaluations', 'approvalDetail', 'notifications', 'security', 'incidents', 'lifecycle',
  'compliance', 'development', 'settings'
];

const capabilitySections: Array<[TenantSection, string]> = [
  ['dashboard', 'dashboard.read'],
  ['organization', 'employees.read'],
  ['organizationManage', 'employees.read'],
  ['journal', 'dashboard.read'],
  ['governance', 'dashboard.read'],
  ['actionCenter', 'dashboard.read']
];

const malformedCapabilities: unknown[] = [
  undefined,
  null,
  'dashboard.read',
  { capability: 'dashboard.read' },
  [''],
  ['   '],
  ['dashboard.read', 42],
  ['dashboard.read', null],
  ['dashboard.read', undefined]
];

const malformedSessions: Array<[string, unknown]> = [
  ['missing email', { ...makeSessionSummary(), email: undefined }],
  ['blank display name', { ...makeSessionSummary(), displayName: '   ' }],
  ['missing tenant', { ...makeSessionSummary(), tenantId: '' }],
  ['non-string role', { ...makeSessionSummary(), role: 42 }],
  ['missing auth method', { ...makeSessionSummary(), authMethod: undefined }],
  ['missing session kind', { ...makeSessionSummary(), sessionKind: undefined }],
  ['missing restriction scope', { ...makeSessionSummary(), restricted: undefined }],
  ['non-boolean restriction scope', { ...makeSessionSummary(), restricted: 'false' }],
  ['missing allowed actions', { ...makeSessionSummary(), allowedActions: undefined }],
  ['malformed allowed actions', { ...makeSessionSummary(), allowedActions: ['sso.restore', 42] }],
  ['blank allowed action', { ...makeSessionSummary(), allowedActions: [' '] }],
  ['missing capabilities', { ...makeSessionSummary(), capabilities: undefined }],
  ['malformed capabilities', { ...makeSessionSummary(), capabilities: ['dashboard.read', 42] }],
  ['missing effective access', { ...makeSessionSummary(), effectiveAccess: undefined }],
  ['malformed effective access', { ...makeSessionSummary(), effectiveAccess: { canReadChat: true, canReadCollaboration: true, collaborationScope: 'invalid' } }]
];

describe('session summary validation', () => {
  it.each(['Standard', 'standard', 'STANDARD'])('recognizes %s as standard without trimming', sessionKind => {
    expect(isRestrictedSessionKind(sessionKind)).toBe(false);
  });

  it.each([' Standard ', 'Emergency', 'Restricted', '', undefined, null, 42])('treats %s as restricted or invalid', sessionKind => {
    expect(isRestrictedSessionKind(sessionKind)).toBe(true);
  });

  it('validates complete summaries and effective-access invariants', () => {
    expect(isValidSessionSummary(makeSessionSummary())).toBe(true);
    expect(isValidAllowedActions([])).toBe(true);
    expect(isValidAllowedActions(['sso.restore', 'account.access'])).toBe(true);
    expect(isValidAllowedActions(['sso.restore', ' '])).toBe(false);
    expect(hasValidSessionRestriction(makeSessionSummary({ restricted: true, allowedActions: ['sso.restore'] }))).toBe(true);
    expect(hasValidSessionRestriction(makeSessionSummary({ restricted: 'true' as unknown as boolean }))).toBe(false);
    expect(isValidEffectiveAccess({ canReadChat: false, canReadCollaboration: false, collaborationScope: 'none' })).toBe(true);
    expect(isValidEffectiveAccess({ canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' })).toBe(true);
    expect(isValidEffectiveAccess({ canReadChat: false, canReadCollaboration: true, collaborationScope: 'participant' })).toBe(true);
    expect(isValidEffectiveAccess({ canReadChat: true, canReadCollaboration: false, collaborationScope: 'none' })).toBe(false);
    expect(isValidEffectiveAccess({ canReadChat: false, canReadCollaboration: false, collaborationScope: 'observer' })).toBe(false);
  });

  it.each(malformedSessions)('rejects %s', (_label, session) => {
    expect(isValidSessionSummary(session)).toBe(false);
  });
});

describe('tenant access policy', () => {
  it('preserves raw capabilities and deduplicates case-insensitively', () => {
    const access = getTenantAccess(makeSessionSummary({ capabilities: mixedCapabilities }));

    expect(access.capabilityDataValid).toBe(true);
    expect(access.capabilities).toEqual([
      ' Dashboard.Read ',
      'PROJECTS.READ',
      'Employees.Read',
      'Reports.Read',
      'Models.Read',
      'Budget.Read',
      'Memory.Read',
      'Journal.Read',
      'Action_Center.Read',
      'Escalations.Read',
      'Incident.Read',
      'Audit.Read',
      'Performance.Review.Read',
      'Self.Manage',
      'Tenant.Manage',
      'Future.Capability'
    ]);
  });

  it.each(['Owner', 'CoOwner', 'Member'])('fails closed for malformed %s capability data', role => {
    for (const capabilities of malformedCapabilities) {
      const access = getTenantAccess(makeSessionSummary({ role, capabilities: capabilities as string[] }));
      expect(access.capabilityDataValid).toBe(false);
      expect(access.sessionDataValid).toBe(false);
      expect(allSections.every(section => !canAccessTenantSection(access, section))).toBe(true);
      expect(isPrimaryOwner(access)).toBe(false);
      expect(isOwnerRole(access)).toBe(false);
      expect(canWriteTenant(access)).toBe(false);
      expect(canDecideApproval(access, 'employee.offboard')).toBe(false);
      expect(canActivateRestrictedTools(access)).toBe(false);
      expect(canManageMemory(access)).toBe(false);
      expect(canReadButlerReports(access)).toBe(false);
    }
  });

  it.each(malformedSessions)('fails closed for a standard session with %s', (_label, value) => {
    const access = getTenantAccess(value as SessionSummary);
    expect(access.sessionDataValid).toBe(false);
    expect(allSections.every(section => !canAccessTenantSection(access, section))).toBe(true);
    expect(canReadChat(value as SessionSummary)).toBe(false);
    expect(canReadCollaboration(value as SessionSummary)).toBe(false);
  });

  it.each(['Owner', 'CoOwner', 'Member'])('fails closed for malformed %s core identity in restricted sessions', role => {
    const session = { ...makeSessionSummary({ role, sessionKind: 'Emergency' }), email: '' };
    const access = getTenantAccess(session);
    expect(hasValidSessionCore(session)).toBe(false);
    expect(access.sessionDataValid).toBe(false);
    expect(canAccessTenantSection(access, 'settings')).toBe(false);
    expect(canRestoreSso(access)).toBe(false);
  });

  it.each<[string, boolean, boolean]>([
    ['Owner', true, true],
    ['CoOwner', false, true],
    ['owner', false, false],
    ['coowner', false, false],
    [' Owner ', false, false],
    ['CoOwner ', false, false],
    ['Auditor', false, false],
    ['Member', false, false]
  ])('uses exact role values for %s', (role, primaryOwner, ownerRole) => {
    const access = getTenantAccess(makeSessionSummary({ role }));
    expect(isPrimaryOwner(access)).toBe(primaryOwner);
    expect(isOwnerRole(access)).toBe(ownerRole);
  });

  it('uses server restriction scope while failing closed for non-standard kinds', () => {
    const scopedStandard = getTenantAccess(makeSessionSummary({
      role: 'Owner', restricted: true, allowedActions: ['sso.restore']
    }));
    expect(scopedStandard.restricted).toBe(true);
    expect(scopedStandard.sessionDataValid).toBe(true);
    expect(allSections.filter(section => canAccessTenantSection(scopedStandard, section))).toEqual(['settings']);
    expect(canReadEmployees(scopedStandard)).toBe(false);

    const nonStandard = getTenantAccess(makeSessionSummary({
      role: 'Owner', sessionKind: 'Emergency', restricted: false, allowedActions: []
    }));
    expect(nonStandard.restricted).toBe(true);
    expect(allSections.filter(section => canAccessTenantSection(nonStandard, section))).toEqual(['settings']);
    expect(canReadEmployees(nonStandard)).toBe(false);
  });

  it('fails closed for an unrestricted session with a non-empty allowlist', () => {
    const session = makeSessionSummary({ restricted: false, allowedActions: ['sso.restore'] });
    const access = getTenantAccess(session);

    expect(hasValidSessionRestriction(session)).toBe(false);
    expect(access.sessionDataValid).toBe(false);
    expect(access.allowedActions).toEqual([]);
    expect(allSections.every(section => !canAccessTenantSection(access, section))).toBe(true);
    expect(canReadChat(session)).toBe(false);
    expect(canReadCollaboration(session)).toBe(false);
  });

  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['Owner', { role: 'Owner' }, true],
    ['CoOwner', { role: 'CoOwner' }, true],
    ['employee reader', { capabilities: ['employees.read'] }, true],
    ['case-insensitive employee reader', { capabilities: ['Employees.Read'] }, true],
    ['padded employee reader', { capabilities: [' employees.read'] }, false],
    ['member without capability', { capabilities: [] }, false],
    ['restricted Owner', { role: 'Owner', restricted: true, allowedActions: ['account.access'] }, false],
    ['non-standard Owner', { role: 'Owner', sessionKind: 'Restricted', restricted: false }, false],
    ['malformed capabilities', { role: 'Owner', capabilities: ['employees.read', 42] as unknown as string[] }, false]
  ])('gates employee lookup for %s', (_label, overrides, expected) => {
    expect(canReadEmployees(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });

  it('lets Owner and CoOwner bypass capability requirements except primary-Owner-only billing', () => {
    const owner = getTenantAccess(makeSessionSummary({ role: 'Owner', capabilities: ['unknown.capability'] }));
    const coOwner = getTenantAccess(makeSessionSummary({ role: 'CoOwner', capabilities: ['unknown.capability'] }));

    expect(allSections.every(section => canAccessTenantSection(owner, section))).toBe(true);
    expect(allSections.filter(section => canAccessTenantSection(coOwner, section))).toEqual(
      allSections.filter(section => section !== 'billing')
    );
    expect(canAccessTenantSection(coOwner, 'billing')).toBe(false);
  });

  it('keeps billing primary-Owner-only even when a member has billing capabilities', () => {
    const member = getTenantAccess(makeSessionSummary({ capabilities: ['billing.read', 'billing.manage', 'tenant.write'] }));
    expect(canAccessTenantSection(member, 'billing')).toBe(false);
    expect(isPrimaryOwner(member)).toBe(false);
  });

  it.each(capabilitySections)('requires the exact capability for %s', (section, capability) => {
    expect(canAccessTenantSection(getTenantAccess(makeSessionSummary({ capabilities: [capability] })), section)).toBe(true);
    expect(canAccessTenantSection(getTenantAccess(makeSessionSummary({ capabilities: [capability.toUpperCase()] })), section)).toBe(true);
    expect(canAccessTenantSection(getTenantAccess(makeSessionSummary({ capabilities: [` ${capability}`] })), section)).toBe(false);
    expect(canAccessTenantSection(getTenantAccess(makeSessionSummary({ capabilities: ['unknown.capability'] })), section)).toBe(false);
  });

  it('keeps member-readable sections available without documentation-only capabilities', () => {
    const member = getTenantAccess(makeSessionSummary({ capabilities: ['Future.Capability'] }));
    for (const section of memberReadableSections) {
      expect(canAccessTenantSection(member, section), section).toBe(true);
    }
    for (const [section] of capabilitySections) {
      expect(canAccessTenantSection(member, section), section).toBe(false);
    }
  });

  it('does not translate documentation-only names into backend capabilities', () => {
    const member = getTenantAccess(makeSessionSummary({ capabilities: [
      'organization.read', 'organization.write', 'journal.read', 'action_center.read',
      'incident.read', 'audit.read', 'self.manage', 'tenant.manage'
    ] }));
    expect(canAccessTenantSection(member, 'dashboard')).toBe(false);
    expect(canAccessTenantSection(member, 'organization')).toBe(false);
    expect(canAccessTenantSection(member, 'organizationManage')).toBe(false);
    expect(canAccessTenantSection(member, 'journal')).toBe(false);
    expect(canAccessTenantSection(member, 'governance')).toBe(false);
    expect(canAccessTenantSection(member, 'actionCenter')).toBe(false);
    expect(canAccessTenantSection(member, 'security')).toBe(true);
    expect(canAccessTenantSection(member, 'incidents')).toBe(true);
  });

  it('treats an auditor like any other role for executable API policies', () => {
    const auditor = getTenantAccess(makeSessionSummary({ role: 'Auditor', capabilities: ['audit.read', 'journal.read'] }));
    expect(canAccessTenantSection(auditor, 'security')).toBe(true);
    expect(canAccessTenantSection(auditor, 'journal')).toBe(false);
    expect(canAccessTenantSection(auditor, 'dashboard')).toBe(false);
    expect(canAccessTenantSection(auditor, 'organization')).toBe(false);
    expect(canAccessTenantSection(auditor, 'billing')).toBe(false);
  });

  it.each(['Emergency', 'Restricted', 'emergency', ' Standard ', '', undefined, null, 42])('limits %s sessions to settings recovery only when core identity is valid', sessionKind => {
    const session = makeSessionSummary({ role: 'Owner', sessionKind: sessionKind as string, capabilities: mixedCapabilities });
    const access = getTenantAccess(session);
    expect(access.restricted).toBe(true);
    expect(access.sessionDataValid).toBe(hasValidSessionCore(session));
    expect(allSections.filter(section => canAccessTenantSection(access, section))).toEqual(
      hasValidSessionCore(session) ? ['settings'] : []
    );
    expect(isPrimaryOwner(access)).toBe(false);
    expect(isOwnerRole(access)).toBe(false);
    expect(canWriteTenant(access)).toBe(false);
    expect(canDecideApproval(access, 'employee.offboard')).toBe(false);
    expect(canActivateRestrictedTools(access)).toBe(false);
    expect(canManageMemory(access)).toBe(false);
    expect(canReadButlerReports(access)).toBe(false);
  });

  it('keeps restricted recovery reachable with malformed capability data but never grants actions', () => {
    const access = getTenantAccess(makeSessionSummary({
      role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['sso.restore'],
      capabilities: ['dashboard.read', 42] as unknown as string[]
    }));
    expect(access.capabilityDataValid).toBe(false);
    expect(access.sessionDataValid).toBe(true);
    expect(canAccessTenantSection(access, 'settings')).toBe(true);
    expect(allSections.filter(section => section !== 'settings').every(section => !canAccessTenantSection(access, section))).toBe(true);
    expect(canRestoreSso(access)).toBe(true);
    expect(canActivateRestrictedTools(access)).toBe(false);
  });
});

describe('tenant action predicates', () => {
  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['Owner', { role: 'Owner' }, true],
    ['CoOwner', { role: 'CoOwner' }, true],
    ['tenant.write', { capabilities: ['tenant.write'] }, true],
    ['employees.write', { capabilities: ['employees.write'] }, false],
    ['unknown capability', { capabilities: ['unknown.capability'] }, false],
    ['restricted Owner', { role: 'Owner', sessionKind: 'Emergency' }, false]
  ])('gates tenant writes for %s', (_label, overrides, expected) => {
    expect(canWriteTenant(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });

  it.each<[string, string, boolean]>([
    ['employee.offboard', 'approval.employee.offboard', true],
    ['employee.offboard', 'APPROVAL.EMPLOYEE.OFFBOARD', true],
    ['employee.offboard', ' approval.employee.offboard', false],
    ['employee.offboard', 'approval.employee.terminate', false],
    ['employee.terminate', 'approval.employee.terminate', true],
    ['employee.terminate', 'approval.employee.offboard', false],
    ['hiring.hire', 'approval.hiring.hire', true],
    ['hiring.hire', 'approval.hiring.rehire', false],
    ['hiring.rehire', 'approval.hiring.rehire', true],
    ['hiring.rehire', 'approval.hiring.hire', false]
  ])('requires the exact capability for %s', (actionType, capability, expected) => {
    expect(canDecideApproval(getTenantAccess(makeSessionSummary({ capabilities: [capability] })), actionType)).toBe(expected);
  });

  it.each<[string, string, boolean]>([
    ['approval.release.execute', 'release.execute', true],
    ['APPROVAL.CUSTOM', 'custom.action', true],
    [' approval.custom', 'custom.action', false],
    ['approval.custom ', 'custom.action', true],
    ['\tapproval.custom', 'custom.action', false],
    ['approval.custom\t', 'custom.action', true],
    ['approval.decide', 'custom.action', true],
    ['approvals.decide', 'custom.action', false],
    ['tenant.write', 'release.execute', false]
  ])('gates unknown approval actions with raw approval-prefix capability %s', (capability, actionType, expected) => {
    expect(canDecideApproval(getTenantAccess(makeSessionSummary({ capabilities: [capability] })), actionType)).toBe(expected);
  });

  it.each(['Owner', 'CoOwner'])('lets %s bypass approval capability requirements', role => {
    const access = getTenantAccess(makeSessionSummary({ role }));
    expect(canDecideApproval(access, 'employee.offboard')).toBe(true);
    expect(canDecideApproval(access, 'unknown.action')).toBe(true);
  });

  it('never lets tenant.write alone authorize approval decisions', () => {
    const access = getTenantAccess(makeSessionSummary({ capabilities: ['tenant.write'] }));
    expect(canDecideApproval(access, 'employee.offboard')).toBe(false);
    expect(canDecideApproval(access, 'release.execute')).toBe(false);
  });

  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['Owner', { role: 'Owner' }, true],
    ['CoOwner', { role: 'CoOwner' }, true],
    ['tools.restricted.activate', { capabilities: ['tools.restricted.activate'] }, true],
    ['uppercase activation', { capabilities: ['TOOLS.RESTRICTED.ACTIVATE'] }, true],
    ['padded activation', { capabilities: [' tools.restricted.activate'] }, false],
    ['tools.restrict', { capabilities: ['tools.restrict'] }, false],
    ['tenant.write', { capabilities: ['tenant.write'] }, false],
    ['restricted Owner', { role: 'Owner', sessionKind: 'Emergency' }, false]
  ])('gates restricted-tool activation for %s', (_label, overrides, expected) => {
    expect(canActivateRestrictedTools(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });

  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['standard Owner', { role: 'Owner' }, false],
    ['restricted standard Owner', { role: 'Owner', restricted: true, allowedActions: ['account.access', 'sso.restore'] }, true],
    ['Emergency Owner', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['sso.restore', 'account.access'] }, true],
    ['Emergency CoOwner', { role: 'CoOwner', sessionKind: 'Emergency', restricted: true, allowedActions: ['account.access', 'sso.restore'] }, true],
    ['Emergency without restore action', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['account.access'] }, false],
    ['Emergency with wrong-case action', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['SSO.RESTORE'] }, false],
    ['Emergency with leading whitespace', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [' sso.restore'] }, false],
    ['Emergency with trailing whitespace', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['sso.restore '] }, false],
    ['Emergency Member', { role: 'Member', sessionKind: 'Emergency', restricted: true, allowedActions: ['sso.restore'] }, false],
    ['Restricted without restore action', { role: 'Owner', sessionKind: 'Restricted', restricted: true, allowedActions: ['account.access'] }, false],
    ['Restricted with restore action', { role: 'Owner', sessionKind: 'Restricted', restricted: true, allowedActions: ['sso.restore'] }, true],
    ['non-standard server mismatch with allowlist', { role: 'Owner', sessionKind: 'emergency', restricted: false, allowedActions: ['sso.restore'] }, false],
    ['malformed allowed actions', { role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: ['sso.restore', 42] as unknown as string[] }, false]
  ])('gates SSO recovery for %s', (_label, overrides, expected) => {
    expect(canRestoreSso(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });

  it.each<[string, Partial<SessionSummary>, boolean, boolean]>([
    ['valid observer', {}, true, true],
    ['denied effective access', { effectiveAccess: { canReadChat: false, canReadCollaboration: false, collaborationScope: 'none' } }, false, false],
    ['restricted with reported access', { sessionKind: 'Emergency' }, false, false],
    ['malformed core', { email: '' }, false, false],
    ['malformed effective access', { effectiveAccess: { canReadChat: true } as SessionSummary['effectiveAccess'] }, false, false]
  ])('fails chat and collaboration closed for %s', (_label, overrides, chat, collaboration) => {
    const session = makeSessionSummary(overrides);
    expect(canReadChat(session)).toBe(chat);
    expect(canReadCollaboration(session)).toBe(collaboration);
  });

  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['Owner', { role: 'Owner' }, true],
    ['CoOwner', { role: 'CoOwner' }, true],
    ['memory governor capability', { capabilities: ['memory.govern', 'tenant.write'] }, false],
    ['restricted Owner', { role: 'Owner', sessionKind: 'Emergency' }, false]
  ])('gates memory governor actions for %s', (_label, overrides, expected) => {
    expect(canManageMemory(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });

  it.each<[string, Partial<SessionSummary>, boolean]>([
    ['Owner', { role: 'Owner' }, true],
    ['CoOwner', { role: 'CoOwner' }, true],
    ['reports.read', { capabilities: ['reports.read'] }, true],
    ['butler.read', { capabilities: ['butler.read'] }, false],
    ['restricted Owner', { role: 'Owner', sessionKind: 'Emergency' }, false]
  ])('gates Butler report history for %s', (_label, overrides, expected) => {
    expect(canReadButlerReports(getTenantAccess(makeSessionSummary(overrides)))).toBe(expected);
  });
});

const navigationSections: Array<[TenantSection, string]> = [
  ['dashboard', 'dashboard'],
  ['projects', 'projects'],
  ['butler', 'butler'],
  ['organization', 'organization'],
  ['organizationManage', 'organizationManage'],
  ['workflows', 'workflows'],
  ['recruitment', 'recruitment'],
  ['performance', 'performance'],
  ['performanceActions', 'performanceActions'],
  ['models', 'models'],
  ['budget', 'budget'],
  ['runtimePolicy', 'runtimePolicy'],
  ['billing', 'billing'],
  ['knowledge', 'knowledge'],
  ['journal', 'journal'],
  ['agentGovernance', 'agentGovernance'],
  ['evaluations', 'evaluations'],
  ['governance', 'governance'],
  ['actionCenter', 'actionCenter'],
  ['notifications', 'notifications'],
  ['security', 'security'],
  ['incidents', 'incidents'],
  ['lifecycle', 'lifecycle'],
  ['compliance', 'compliance'],
  ['development', 'components'],
  ['settings', 'settings']
];

describe('navigation and section access parity', () => {
  it.each<[string, SessionSummary]>([
    ['Owner', makeSessionSummary({ role: 'Owner', capabilities: ['unknown.capability'] })],
    ['CoOwner', makeSessionSummary({ role: 'CoOwner', capabilities: ['unknown.capability'] })],
    ['Member with mixed capabilities', makeSessionSummary({ capabilities: mixedCapabilities })],
    ['Member without capabilities', makeSessionSummary()],
    ['Auditor', makeSessionSummary({ role: 'Auditor', capabilities: ['audit.read'] })],
    ['Emergency', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', capabilities: mixedCapabilities })]
  ])('keeps %s navigation aligned with direct section checks', (_label, session) => {
    const access = getTenantAccess(session);
    const navigation = buildTenantNavigation({
      translate: key => key,
      access,
      canReadChat: true,
      canReadCollaboration: true,
      development: true
    });
    const keys = new Set(navigation.flatMap(group => group.items.map(item => item.key)));

    for (const [section, key] of navigationSections) {
      expect(keys.has(key), `${section} navigation parity`).toBe(canAccessTenantSection(access, section));
    }
    if (access.restricted) {
      expect([...keys]).toEqual(['settings']);
      expect(keys.has('messages')).toBe(false);
      expect(keys.has('collaboration')).toBe(false);
    }
  });

  it('does not let caller-supplied booleans override malformed session denial', () => {
    const access = getTenantAccess({ ...makeSessionSummary(), email: '' });
    const navigation = buildTenantNavigation({
      translate: key => key,
      access,
      canReadChat: true,
      canReadCollaboration: true,
      development: true
    });
    expect(navigation).toEqual([]);
  });

  it('includes incidents navigation for member-readable access', () => {
    const navigation = buildTenantNavigation({
      translate: key => key,
      access: getTenantAccess(makeSessionSummary()),
      canReadChat: false,
      canReadCollaboration: false,
      development: false
    });
    const incidents = navigation.flatMap(group => group.items).find(item => item.key === 'incidents');
    expect(incidents?.path).toBe('/governance/incidents');
  });

  it('does not let effective access override restricted session denial', () => {
    const navigation = buildTenantNavigation({
      translate: key => key,
      access: getTenantAccess(makeSessionSummary({ role: 'Owner', sessionKind: 'Restricted' })),
      canReadChat: true,
      canReadCollaboration: true,
      development: true
    });
    const keys = navigation.flatMap(group => group.items.map(item => item.key));
    expect(keys).toEqual(['settings']);
  });
});

