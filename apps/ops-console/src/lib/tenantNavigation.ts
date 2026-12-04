import { validateReturnTarget } from '@regent/ui-shared';

const tenantsPath = '/tenants';
const validationOrigin = 'https://regent.invalid';

function isTenantListPath(value: string): boolean {
  try {
    const parsed = new URL(value, validationOrigin);
    if (parsed.origin !== validationOrigin) return false;
    const pathname = decodeURIComponent(parsed.pathname).replace(/\/+$/, '');
    return pathname === tenantsPath;
  } catch {
    return false;
  }
}

export function validateTenantListReturnPath(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const validated = validateReturnTarget(value);
  return validated && isTenantListPath(validated) ? validated : null;
}

export function resolveTenantListReturnPath(...values: unknown[]): string {
  for (const value of values) {
    const validated = validateTenantListReturnPath(value);
    if (validated) return validated;
  }
  return tenantsPath;
}

export function tenantDetailPath(tenantId: string, returnTo: unknown): string {
  const params = new URLSearchParams({ returnTo: resolveTenantListReturnPath(returnTo) });
  return `${tenantsPath}/${encodeURIComponent(tenantId)}?${params.toString()}`;
}
