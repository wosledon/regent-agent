import type { SupportGrant } from './api';

export function effectiveGrantStatus(grant: SupportGrant, now = Date.now()): string {
  const expiresAt = Date.parse(grant.expiresAt);
  return (grant.status === 'Pending' || grant.status === 'Active')
    && Number.isFinite(expiresAt)
    && expiresAt <= now
    ? 'Expired'
    : grant.status;
}

export function isMissingLifecycleTimestamp(value: string | null | undefined): boolean {
  return !value || value.startsWith('0001-01-01');
}
