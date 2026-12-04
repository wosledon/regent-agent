import { createContext } from 'react';

export type AuthStatus = 'checking' | 'authenticated' | 'anonymous' | 'permission-denied' | 'error';
export type CollaborationScope = 'none' | 'participant' | 'observer';

export interface EffectiveAccess {
  canReadChat: boolean;
  canReadCollaboration: boolean;
  collaborationScope: CollaborationScope;
}

export const deniedEffectiveAccess: EffectiveAccess = {
  canReadChat: false,
  canReadCollaboration: false,
  collaborationScope: 'none'
};

export interface SessionSummary {
  email: string;
  displayName: string;
  tenantId: string;
  role: string;
  authMethod: string;
  sessionKind: string;
  restricted: boolean;
  allowedActions: string[];
  capabilities: string[];
  effectiveAccess: EffectiveAccess;
}

export function isRestrictedSessionKind(value: unknown): boolean {
  return typeof value !== 'string' || value.toLowerCase() !== 'standard';
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0;
}

export function isValidCapabilities(value: unknown): value is string[] {
  return isValidStringList(value);
}

export function isValidAllowedActions(value: unknown): value is string[] {
  return isValidStringList(value);
}

function isValidStringList(value: unknown): value is string[] {
  if (!Array.isArray(value)) return false;
  for (const entry of value) {
    if (!isNonEmptyString(entry)) return false;
  }
  return true;
}

export function hasValidSessionRestriction(value: unknown): value is Pick<SessionSummary,
  'restricted' | 'allowedActions'> {
  if (!isRecord(value)) return false;
  const { restricted, allowedActions } = value;
  return typeof restricted === 'boolean'
    && isValidAllowedActions(allowedActions)
    && (restricted || allowedActions.length === 0);
}

export function isValidEffectiveAccess(value: unknown): value is EffectiveAccess {
  if (!isRecord(value)) return false;
  const scope = value.collaborationScope;
  if (typeof value.canReadChat !== 'boolean'
    || typeof value.canReadCollaboration !== 'boolean'
    || (scope !== 'none' && scope !== 'participant' && scope !== 'observer')) return false;
  if (scope === 'none' && (value.canReadChat || value.canReadCollaboration)) return false;
  if (scope === 'observer' && (!value.canReadChat || !value.canReadCollaboration)) return false;
  return true;
}

export function hasValidSessionCore(value: unknown): value is Pick<SessionSummary,
  'email' | 'displayName' | 'tenantId' | 'role' | 'authMethod' | 'sessionKind'> {
  if (!isRecord(value)) return false;
  return isNonEmptyString(value.email)
    && isNonEmptyString(value.displayName)
    && isNonEmptyString(value.tenantId)
    && isNonEmptyString(value.role)
    && isNonEmptyString(value.authMethod)
    && isNonEmptyString(value.sessionKind);
}

export function isValidSessionSummary(value: unknown): value is SessionSummary {
  return hasValidSessionCore(value)
    && hasValidSessionRestriction(value)
    && isValidCapabilities((value as Record<string, unknown>).capabilities)
    && isValidEffectiveAccess((value as Record<string, unknown>).effectiveAccess);
}

export interface AuthContextValue {
  status: AuthStatus;
  session: SessionSummary | null;
  error: string | null;
  retry: () => Promise<void>;
  login: (email: string) => Promise<void>;
  passwordLogin: (email: string, password: string) => Promise<void>;
  register: (email: string, password: string, displayName: string, companyName: string) => Promise<string[]>;
  logout: () => Promise<void>;
  switchTenant: (tenantId: string) => Promise<void>;
  emergencyLogin: (tenantId: string, credential: string, purpose: string) => Promise<string>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);
