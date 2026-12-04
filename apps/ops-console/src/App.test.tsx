import { act, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AppThemeProvider } from '@regent/ui-shared';
import { App } from './App';
import i18n from './lib/i18n';
import { canReadOperationsAudit, canWriteOperations } from './lib/operationsPermissions';
import type { OperatorSession } from './lib/api';
import { operationsCapabilities, type OperationsCapability } from './lib/operatorSession';

const apiMocks = vi.hoisted(() => ({
  me: vi.fn(), login: vi.fn(), logout: vi.fn(), backups: vi.fn(), backupCoverage: vi.fn(), backupJobs: vi.fn(), restoreJobs: vi.fn(), status: vi.fn(), operationalStatus: vi.fn(), alerts: vi.fn(),
  tenants: vi.fn(), tenantDetail: vi.fn(), grants: vi.fn(), audit: vi.fn(), auditDetail: vi.fn()
}));
vi.mock('./lib/api', () => ({
  OPS_UNAUTHORIZED_EVENT: 'regent:ops:unauthorized',
  api: apiMocks
}));

const operator: OperatorSession = {
  operator_id: 'operator-42',
  email: 'operator@example.test', display_name: 'Demo Operator', role: 'SRE',
  auth_method: 'Development', session_kind: 'Operator', roles: ['SRE'], can_write: true, can_read_audit: true,
  capabilities: [...operationsCapabilities], emergency: null
};

const viewerCapabilities: OperationsCapability[] = ['ops.session.read', 'tenants.read', 'support.read', 'platform.read', 'observability.read', 'backups.read'];
const viewer: OperatorSession = {
  ...operator,
  role: 'Ops Viewer',
  roles: ['Ops Viewer'],
  can_write: false,
  can_read_audit: false,
  capabilities: viewerCapabilities
};
const tenantAdmin: OperatorSession = {
  ...operator,
  role: 'TenantAdmin',
  roles: ['TenantAdmin'],
  can_read_audit: false,
  capabilities: ['ops.session.read', 'tenants.read', 'tenants.write']
};
const securityAuditor: OperatorSession = {
  ...operator,
  role: 'SecurityAuditor',
  roles: ['SecurityAuditor'],
  can_write: false,
  capabilities: ['ops.session.read', 'support.read', 'platform.read', 'observability.read', 'audit.read']
};
const billingAdmin: OperatorSession = {
  ...operator,
  role: 'BillingAdmin',
  roles: ['BillingAdmin'],
  can_write: false,
  can_read_audit: false,
  capabilities: ['ops.session.read']
};
const roleOnlyBreakGlass: OperatorSession = {
  ...operator,
  role: 'BreakGlassOperator',
  roles: ['BreakGlassOperator'],
  can_write: false,
  can_read_audit: false,
  capabilities: ['ops.session.read']
};

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname}{location.search}{location.hash}</output>;
}

function renderApp(entry = '/login') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[entry]}><AppThemeProvider><LocationProbe /><App /></AppThemeProvider></MemoryRouter></QueryClientProvider>);
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.me.mockRejectedValue({ status: 401 });
  apiMocks.backups.mockResolvedValue([]);
  apiMocks.backupCoverage.mockResolvedValue({});
  apiMocks.backupJobs.mockResolvedValue([]);
  apiMocks.restoreJobs.mockResolvedValue([]);
  apiMocks.tenants.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: new Date().toISOString(), matched_total: 0, summary: { active: 0, suspended: 0, totalEmployees: 0, totalRunners: 0 } });
  apiMocks.grants.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: new Date().toISOString(), matched_total: 0, summary: { pending: 0, active: 0, expired: 0, revoked: 0, total: 0 } });
  apiMocks.alerts.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: new Date().toISOString(), matched_total: 0, truncated: false });
  apiMocks.operationalStatus.mockResolvedValue({
    overall_status: 'Operational', snapshot_at: new Date().toISOString(), last_refreshed_at: new Date().toISOString(),
    generated_at: new Date().toISOString(), checked_at: new Date().toISOString(), components: [], incidents: [],
    deployment_profile: { deployment_id: 'deployment-42', environment: 'test', build_version: 'build-42', operations_storage: 'json_files', read_at: new Date().toISOString() }
  });
  apiMocks.audit.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: 0, truncated: false });
  apiMocks.status.mockResolvedValue({
    overall_status: 'Operational', snapshot_at: '2026-11-27T10:00:00Z', last_refreshed_at: '2026-11-27T10:00:00Z',
    generated_at: '2026-11-27T10:00:00Z', checked_at: '2026-11-27T10:00:00Z', components: [], incidents: []
  });
});

describe('Ops Console', () => {
  it('fails closed unless the validated session explicitly grants Operations writes', () => {
    expect(canWriteOperations(null)).toBe(false);
    expect(canWriteOperations({ ...viewer, capabilities: ['OperatorWriter'] })).toBe(false);
    expect(canWriteOperations({ ...operator, can_write: false })).toBe(false);
    expect(canWriteOperations({ ...operator, can_write: undefined } as unknown as OperatorSession)).toBe(false);
    expect(canWriteOperations({ ...operator, roles: ['UnknownRole'] })).toBe(false);
    expect(canWriteOperations({ ...operator, roles: 'SRE' } as unknown as OperatorSession)).toBe(false);
    expect(canWriteOperations({ ...operator, capabilities: [null] } as unknown as OperatorSession)).toBe(false);
    expect(canWriteOperations({ ...operator, capabilities: ['OperatorReader'] })).toBe(false);
    expect(canWriteOperations(operator)).toBe(true);
    expect(canReadOperationsAudit(operator)).toBe(true);
    expect(canReadOperationsAudit({ ...operator, can_read_audit: false })).toBe(false);
    expect(canReadOperationsAudit({ ...operator, can_read_audit: undefined } as unknown as OperatorSession)).toBe(false);
  });

  it('waits for bootstrap with localized loading feedback', async () => {
    apiMocks.me.mockReturnValue(new Promise(() => undefined));
    renderApp('/backups');

    expect(screen.getByRole('progressbar', { name: 'Checking your session…' })).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('progressbar', { name: '正在检查您的会话…' })).toBeInTheDocument();
  });

  it('keeps the public status page anonymous and independent of the session probe', async () => {
    renderApp('/status');

    expect(await screen.findByRole('heading', { name: 'Platform status' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Return to console' })).toHaveAttribute('href', '/');
    expect(screen.getByTestId('location')).toHaveTextContent('/status');
    expect(screen.queryByRole('heading', { name: 'Operations sign in' })).not.toBeInTheDocument();
    expect(apiMocks.me).not.toHaveBeenCalled();
  });

  it('does not navigate away from public status on a centralized 401', async () => {
    apiMocks.me.mockReturnValue(new Promise(() => undefined));
    renderApp('/status');
    act(() => window.dispatchEvent(new Event('regent:ops:unauthorized')));

    expect(await screen.findByRole('heading', { name: 'Platform status' })).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/status');
  });

  it('renders the operator sign-in page after anonymous bootstrap', async () => {
    renderApp();
    expect(await screen.findByText('Operations sign in')).toBeInTheDocument();
  });

  it('preserves a safe return target through the route guard', async () => {
    renderApp('/backups?scope=all#jobs');
    expect(await screen.findByText('Operations sign in')).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/login?returnTo=%2Fbackups%3Fscope%3Dall%23jobs');
  });

  it('preserves a safe root query and hash return target', async () => {
    renderApp('/?tab=overview#summary');
    expect(await screen.findByText('Operations sign in')).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/login?returnTo=%2F%3Ftab%3Doverview%23summary');
  });

  it('omits only the exact root return target', async () => {
    renderApp('/');
    expect(await screen.findByText('Operations sign in')).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/login');
  });

  it('redirects an authenticated Operator safely and localizes shell-login labels', async () => {
    apiMocks.me.mockResolvedValue(operator);
    renderApp('/login?returnTo=%2Fbackups');

    expect(await screen.findByRole('button', { name: 'Open navigation' })).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/backups');
    expect(screen.getByRole('button', { name: 'Logout' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.getByRole('link', { name: 'Backups' })).toBeInTheDocument();

    await i18n.changeLanguage('zh-CN');
    expect(screen.getByRole('link', { name: '备份' })).toBeInTheDocument();
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape', code: 'Escape' });
    expect(await screen.findByRole('button', { name: '打开导航' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '退出登录' })).toBeInTheDocument();
  });

  it('renders the authenticated overview from operational status with canonical links', async () => {
    apiMocks.me.mockResolvedValue(operator);
    renderApp('/');
    expect(await screen.findByRole('heading', { name: 'Operations Overview' })).toBeInTheDocument();
    expect(await screen.findByText('deployment-42')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Platform/ })).toHaveAttribute('href', '/platform#incidents');
    expect(screen.getByRole('link', { name: /Observability/ })).toHaveAttribute('href', '/observability#alerts');
    expect(apiMocks.operationalStatus).toHaveBeenCalledTimes(1);
    expect(apiMocks.status).not.toHaveBeenCalled();
  });

  it('renders the tenant detail route without billing or quota claims', async () => {
    apiMocks.me.mockResolvedValue(operator);
    apiMocks.tenantDetail.mockResolvedValue({
      account: { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1, version: 3, statusReason: 'Reviewed', updatedAt: '2026-11-26T10:00:00Z' },
      supportGrants: [],
      recentAuditEvents: [{
        id: 'audit-1',
        operator_id: 'operator-42',
        action: 'tenant.status_changed',
        target: 'tenant-a',
        tenant_id: 'tenant-a',
        created_at: '2026-11-26T10:00:00Z',
        request_id: 'request-1',
        before_status: 'Active',
        after_status: 'Suspended',
        reason_recorded: true
      }]
    });
    renderApp('/tenants/tenant-a');

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    expect(screen.getByText('Account metadata')).toBeInTheDocument();
    expect(screen.getByText('Reviewed')).toBeInTheDocument();
    expect(screen.getByText('Support grant history')).toBeInTheDocument();
    expect(screen.getByText('No support grants')).toBeInTheDocument();
    expect(screen.getByText('tenant.status_changed')).toBeInTheDocument();
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(screen.queryByText(/billing|quota/i)).not.toBeInTheDocument();
    expect(apiMocks.tenantDetail).toHaveBeenCalledWith('tenant-a');
  });

  it('shows localized permission denied for TenantAdmin without support.read', async () => {
    apiMocks.me.mockResolvedValue(tenantAdmin);
    apiMocks.tenantDetail.mockResolvedValue({
      account: { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1, version: 3, statusReason: null, updatedAt: '2026-11-26T10:00:00Z' },
      supportGrants: [],
      recentAuditEvents: []
    });
    renderApp('/tenants/tenant-a');

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    expect(screen.getByText('Support grant history')).toBeInTheDocument();
    expect(screen.getAllByText('Permission denied. You do not have access to this operation.')).toHaveLength(2);
    expect(screen.queryByRole('table', { name: 'Support grant history' })).not.toBeInTheDocument();
    expect(screen.queryByText('No support grants')).not.toBeInTheDocument();
    expect(screen.queryByText('Support grant history for this tenant will appear here.')).not.toBeInTheDocument();
    expect(apiMocks.tenantDetail).toHaveBeenCalledWith('tenant-a');

    await i18n.changeLanguage('zh-CN');
    expect(screen.getByText('支持授权历史')).toBeInTheDocument();
    expect(screen.getAllByText('权限不足，无法执行此操作。')).toHaveLength(2);
    expect(screen.queryByText('暂无支持授权')).not.toBeInTheDocument();
  });

  it('shows localized permission denied on tenant details for Ops Viewer without audit access', async () => {
    apiMocks.me.mockResolvedValue(viewer);
    apiMocks.tenantDetail.mockResolvedValue({
      account: { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1, version: 3, statusReason: null, updatedAt: '2026-11-26T10:00:00Z' },
      supportGrants: [],
      recentAuditEvents: []
    });
    renderApp('/tenants/tenant-a');

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    expect(screen.getByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(screen.queryByText('Recent operations')).not.toBeInTheDocument();
    expect(screen.queryByText('No operations yet')).not.toBeInTheDocument();

    await i18n.changeLanguage('zh-CN');
    expect(screen.getByText('权限不足，无法执行此操作。')).toBeInTheDocument();
  });

  it('hides audit navigation and blocks direct audit routes without the validated flag', async () => {
    apiMocks.me.mockResolvedValue(viewer);
    renderApp('/audit');

    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Operations Audit' })).not.toBeInTheDocument();
    expect(apiMocks.audit).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.queryByRole('link', { name: 'Audit' })).not.toBeInTheDocument();
  });

  it('renders and queries the paged audit contract only for audit readers', async () => {
    apiMocks.me.mockResolvedValue(operator);
    apiMocks.audit.mockResolvedValue({
      items: [{
        id: 'audit-1',
        operator_id: 'operator-42',
        action: 'tenant.status_changed',
        target: 'tenant-a',
        tenant_id: 'tenant-a',
        created_at: '2026-11-27T10:00:00Z',
        request_id: 'request-1',
        before_status: 'Active',
        after_status: 'Suspended',
        reason_recorded: true
      }],
      next_cursor: null,
      snapshot_at: '2026-11-27T10:01:00Z',
      matched_total: 1,
      truncated: false
    });
    renderApp('/audit');

    expect(await screen.findByRole('heading', { name: 'Operations Audit' })).toBeInTheDocument();
    expect(await screen.findByText('tenant.status_changed')).toBeInTheDocument();
    expect(screen.getByText('tenant-a')).toBeInTheDocument();
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(apiMocks.audit).toHaveBeenCalledWith({}, { signal: expect.any(AbortSignal) });
    fireEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.getByRole('link', { name: 'Audit' })).toHaveAttribute('href', '/audit');
  });

  it('limits TenantAdmin direct routes and navigation to tenant account access', async () => {
    apiMocks.me.mockResolvedValue(tenantAdmin);
    renderApp('/backups');

    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(apiMocks.backups).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.getByRole('link', { name: 'Tenants' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Backups' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Support Grants' })).not.toBeInTheDocument();
  });

  it('allows SecurityAuditor investigation and audit routes but denies backup data', async () => {
    apiMocks.me.mockResolvedValue(securityAuditor);
    renderApp('/backups');

    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(apiMocks.backups).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.getByRole('link', { name: 'Audit' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Support grants' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Backups' })).not.toBeInTheDocument();
  });

  it('does not query tenants from SupportPage for SecurityAuditor', async () => {
    apiMocks.me.mockResolvedValue(securityAuditor);
    renderApp('/support-grants');

    expect(await screen.findByRole('heading', { name: 'Support Grants' })).toBeInTheDocument();
    expect(apiMocks.grants).toHaveBeenCalled();
    expect(apiMocks.tenants).not.toHaveBeenCalled();
  });

  it('gives BillingAdmin no current Ops data route', async () => {
    apiMocks.me.mockResolvedValue(billingAdmin);
    renderApp('/tenants');

    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(apiMocks.tenants).not.toHaveBeenCalled();
  });

  it('denies platform writes and reads to a role-only BreakGlass session', async () => {
    apiMocks.me.mockResolvedValue(roleOnlyBreakGlass);
    renderApp('/platform');

    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(apiMocks.operationalStatus).not.toHaveBeenCalled();
  });

  it('renders a localized not-found state without redirecting unknown routes', async () => {
    apiMocks.me.mockResolvedValue(operator);
    renderApp('/missing-route');

    expect(await screen.findByText('The requested resource was not found.')).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/missing-route');
  });

  it('redirects the legacy support route to the canonical support-grants route', async () => {
    apiMocks.me.mockResolvedValue(operator);
    renderApp('/support?page=2');

    expect(await screen.findByRole('heading', { name: 'Support Grants' })).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent('/support-grants?page=2');
  });
});
