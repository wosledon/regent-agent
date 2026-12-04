import { describe, expect, it } from 'vitest';
import { resolveTenantListReturnPath, tenantDetailPath, validateTenantListReturnPath } from './tenantNavigation';

describe('tenant navigation return paths', () => {
  it('preserves the complete tenant-list URL', () => {
    const returnTo = '/tenants?search=alp&status=Active&sort=updatedAt&direction=desc&cursor=current&previous=&previous=prior&page=3#rows';
    expect(validateTenantListReturnPath(returnTo)).toBe(returnTo);
    expect(resolveTenantListReturnPath(returnTo)).toBe(returnTo);
  });

  it.each([
    'https://evil.example/tenants',
    '//evil.example/tenants',
    '/\\evil.example/tenants',
    '/%2Fevil.example/tenants',
    '/support-grants',
    '/tenants/tenant-a',
    '/tenants\n?search=alp'
  ])('rejects unsafe or non-list return path %s', value => {
    expect(validateTenantListReturnPath(value)).toBeNull();
    expect(resolveTenantListReturnPath(value)).toBe('/tenants');
  });

  it('falls back to the tenant list and encodes the return path in detail links', () => {
    const returnTo = '/tenants?search=alp&page=2';
    const detail = tenantDetailPath('tenant/a', returnTo);
    const parsed = new URL(detail, 'https://regent.invalid');
    expect(parsed.pathname).toBe('/tenants/tenant%2Fa');
    expect(parsed.searchParams.get('returnTo')).toBe(returnTo);
    expect(tenantDetailPath('tenant-a', 'https://evil.example/tenants')).toContain('returnTo=%2Ftenants');
  });
});
