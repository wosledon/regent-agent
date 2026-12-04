import type { OperatorEmergencySession, OperatorSession } from './api';

export class InvalidOperatorSessionError extends Error {
  readonly status = 403;

  constructor() {
    super('Invalid operator session.');
    this.name = 'InvalidOperatorSessionError';
  }
}

export const operationsCapabilities = [
  'ops.session.read',
  'tenants.read',
  'tenants.write',
  'support.read',
  'support.write',
  'platform.read',
  'platform.write',
  'observability.read',
  'observability.write',
  'backups.read',
  'backups.write',
  'restores.request',
  'restores.approve',
  'audit.read'
] as const;

export type OperationsCapability = typeof operationsCapabilities[number];

const allCapabilities: readonly OperationsCapability[] = operationsCapabilities;

const roleCapabilities = new Map<string, readonly OperationsCapability[]>([
  ['SRE', allCapabilities],
  ['Ops Viewer', ['ops.session.read', 'tenants.read', 'support.read', 'platform.read', 'observability.read', 'backups.read']],
  ['OperationsAdmin', allCapabilities],
  ['TenantAdmin', ['ops.session.read', 'tenants.read', 'tenants.write']],
  ['SecurityAuditor', ['ops.session.read', 'support.read', 'platform.read', 'observability.read', 'audit.read']],
  ['BillingAdmin', ['ops.session.read']],
  ['BreakGlassOperator', ['ops.session.read']]
]);

const capabilitySet = new Set<string>(operationsCapabilities);
const rfc3339DateTimePattern = /^(\d{4})-(\d{2})-(\d{2})[Tt](\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?(?:[Zz]|([+-])(\d{2}):(\d{2}))$/;

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0;
}

function isStringArray(value: unknown): value is string[] {
  return Array.isArray(value) && value.every(isNonEmptyString);
}

function isLeapYear(year: number): boolean {
  return year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
}

function daysInMonth(year: number, month: number): number {
  if (month === 2) return isLeapYear(year) ? 29 : 28;
  return [4, 6, 9, 11].includes(month) ? 30 : 31;
}

function parseRfc3339DateTime(value: unknown): number | null {
  if (typeof value !== 'string') return null;
  const match = rfc3339DateTimePattern.exec(value);
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const hour = Number(match[4]);
  const minute = Number(match[5]);
  const second = Number(match[6]);
  const offsetHour = match[9] === undefined ? 0 : Number(match[9]);
  const offsetMinute = match[10] === undefined ? 0 : Number(match[10]);
  if (month < 1 || month > 12 || day < 1 || day > daysInMonth(year, month)
    || hour > 23 || minute > 59 || second > 59 || offsetHour > 23 || offsetMinute > 59) return null;
  const normalized = value.replace(/t/i, 'T').replace(/z$/i, 'Z');
  const timestamp = Date.parse(normalized);
  return Number.isFinite(timestamp) ? timestamp : null;
}

function isOperatorSessionKind(value: unknown): value is string {
  return typeof value === 'string' && value.toLowerCase() === 'operator';
}

function isOperatorRole(value: unknown): value is string {
  return typeof value === 'string' && roleCapabilities.has(value);
}

function isOperatorRoles(value: unknown): value is string[] {
  if (!Array.isArray(value) || value.length === 0 || !value.every(isOperatorRole)) return false;
  return new Set(value).size === value.length;
}

function isEmergency(value: unknown, operatorId: string, now: number): value is OperatorEmergencySession {
  if (!isRecord(value) || !isNonEmptyString(value.reason) || !isStringArray(value.approved_by)
    || value.approved_by.length !== 2) return false;
  const expiresAt = parseRfc3339DateTime(value.expires_at);
  const approvals = value.approved_by.map(approval => approval.toLowerCase());
  return expiresAt !== null && expiresAt > now
    && new Set(approvals).size === 2
    && approvals.every(approval => approval !== operatorId.toLowerCase());
}

function expectedCapabilities(roles: readonly string[], emergency: OperatorEmergencySession | null, operatorId: string, now: number): OperationsCapability[] {
  const validEmergency = emergency !== null && isEmergency(emergency, operatorId, now);
  const capabilities = new Set<OperationsCapability>();
  for (const role of roles) {
    if (role === 'BreakGlassOperator') {
      capabilities.add('ops.session.read');
      if (validEmergency) for (const capability of allCapabilities) capabilities.add(capability);
      continue;
    }
    for (const capability of roleCapabilities.get(role) ?? []) capabilities.add(capability);
  }
  return allCapabilities.filter(capability => capabilities.has(capability));
}

function sameStrings(left: readonly string[], right: readonly string[]): boolean {
  return left.length === right.length && left.every((value, index) => value === right[index]);
}

function isWriteCapability(capability: string): boolean {
  return capability.endsWith('.write') || capability === 'restores.request' || capability === 'restores.approve';
}

export function isOperatorSession(value: unknown): value is OperatorSession {
  if (!isRecord(value)) return false;
  const role = value.role;
  if (!isNonEmptyString(value.operator_id)
    || !isNonEmptyString(value.email)
    || !isNonEmptyString(value.display_name)
    || !isOperatorRole(role)
    || !isNonEmptyString(value.auth_method)
    || !isOperatorSessionKind(value.session_kind)
    || !isOperatorRoles(value.roles)
    || !value.roles.includes(role)) return false;
  const now = Date.now();
  const emergency = value.emergency === null ? null : value.emergency;
  if (emergency !== null && !isEmergency(emergency, value.operator_id, now)) return false;
  if (emergency !== null && !value.roles.includes('BreakGlassOperator')) return false;
  const expected = expectedCapabilities(value.roles, emergency, value.operator_id, now);
  return isStringArray(value.capabilities)
    && value.capabilities.every(capability => capabilitySet.has(capability))
    && new Set(value.capabilities).size === value.capabilities.length
    && sameStrings(value.capabilities, expected)
    && typeof value.can_write === 'boolean'
    && value.can_write === expected.some(isWriteCapability)
    && typeof value.can_read_audit === 'boolean'
    && value.can_read_audit === expected.includes('audit.read');
}

export function parseOperatorSession(value: unknown): OperatorSession {
  if (!isOperatorSession(value)) throw new InvalidOperatorSessionError();
  return {
    operator_id: value.operator_id,
    email: value.email,
    display_name: value.display_name,
    role: value.role,
    auth_method: value.auth_method,
    session_kind: value.session_kind,
    capabilities: value.capabilities,
    roles: value.roles,
    can_write: value.can_write,
    can_read_audit: value.can_read_audit,
    emergency: value.emergency
  };
}
