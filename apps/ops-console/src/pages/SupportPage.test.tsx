import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { AppThemeProvider } from '@regent/ui-shared';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SupportPage } from './SupportPage';
import i18n from '../lib/i18n';
import { createOpsFormatter } from '../lib/formatting';
import { effectiveGrantStatus } from '../lib/grantLifecycle';
import type { SupportGrant, TenantAccount } from '../lib/api';

const apiMocks = vi.hoisted(() => ({
  grants: vi.fn(), tenants: vi.fn(), createGrant: vi.fn(), approveGrant: vi.fn(), revokeGrant: vi.fn()
}));
vi.mock('../lib/api', () => ({ api: apiMocks, createWriteIntent: () => ({ idempotencyKey: 'support-write-intent' }) }));

const tenants: TenantAccount[] = [
  { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1, version: 1, updatedAt: '2026-11-26T10:00:00Z' },
  { id: 'tenant-b', name: 'Beta', status: 'Active', employees: 4, runnerCount: 2, version: 1, updatedAt: '2026-11-26T10:00:00Z' }
];
const activeGrant: SupportGrant = {
  id: 'grant-1', tenantId: 'tenant-b', operatorId: 'operator-1', scope: 'read-only',
  expiresAt: '2099-11-25T11:00:00Z', status: 'Active', approvalRef: 'tenant-approval-1',
  createdAt: '2026-11-26T10:00:00Z', approvedAt: '2026-11-26T10:05:00Z', revokedAt: null, revokedBy: null
};
const diagnosticsGrant: SupportGrant = {
  id: 'grant-2', tenantId: 'tenant-a', operatorId: 'operator-2', scope: 'diagnostics',
  expiresAt: '2099-11-25T12:00:00Z', status: 'Pending', approvalRef: 'tenant-approval-2',
  createdAt: '2026-11-26T10:00:00Z', approvedAt: null, revokedAt: null, revokedBy: null
};

function page(
  items: SupportGrant[],
  matchedTotal = items.length,
  summary = {
    pending: items.filter(grant => effectiveGrantStatus(grant) === 'Pending').length,
    active: items.filter(grant => effectiveGrantStatus(grant) === 'Active').length,
    expired: items.filter(grant => effectiveGrantStatus(grant) === 'Expired').length,
    revoked: items.filter(grant => effectiveGrantStatus(grant) === 'Revoked').length,
    total: items.length
  },
  nextCursor: string | null = null
) {
  return { items, next_cursor: nextCursor, snapshot_at: '2026-11-27T10:00:00Z', matched_total: matchedTotal, summary };
}

function renderPage(canWrite = true, canReadTenants = true, workspace = 'all') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[`/support-grants?workspace=${workspace}`]}><AppThemeProvider><SupportPage operatorId="operator-1" canWrite={canWrite} canReadTenants={canReadTenants} /></AppThemeProvider></MemoryRouter></QueryClientProvider>);
}

function useMobileViewport() {
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 390 });
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.tenants.mockResolvedValue({
    items: tenants,
    next_cursor: null,
    snapshot_at: '2026-11-27T10:00:00Z',
    matched_total: tenants.length,
    summary: { active: 2, suspended: 0, totalEmployees: 6, totalRunners: 3 }
  });
  apiMocks.grants.mockResolvedValue(page([activeGrant]));
  apiMocks.createGrant.mockResolvedValue({ ...activeGrant, id: 'grant-2', status: 'Pending' });
  apiMocks.approveGrant.mockResolvedValue(activeGrant);
  apiMocks.revokeGrant.mockResolvedValue(undefined);
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
});

describe('SupportPage', () => {
  it('requires an explicit loaded tenant selection and reuses a stable create intent', async () => {
    renderPage();
    const request = await screen.findByRole('button', { name: 'Request 30-minute read-only grant' });
    expect(request).toBeDisabled();
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Tenant' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Beta' }));
    fireEvent.change(screen.getByRole('textbox', { name: 'Tenant approval reference' }), { target: { value: 'tenant-approval-1' } });
    fireEvent.click(request);

    await waitFor(() => expect(apiMocks.createGrant).toHaveBeenCalledWith('tenant-b', 'tenant-approval-1', { idempotencyKey: 'support-write-intent' }));
    expect(await screen.findByText('Support grant requested.')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('支持授权已申请。')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });

  it('uses global grant summary metrics instead of current-page rows', async () => {
    apiMocks.grants.mockResolvedValue(page([activeGrant], 1, {
      pending: 12, active: 34, expired: 5, revoked: 6, total: 57
    }));
    renderPage(false);

    expect(await screen.findByText('12 pending approvals')).toBeInTheDocument();
    expect(screen.getByText('34 active support grants')).toBeInTheDocument();
    expect(screen.getByText('5')).toBeInTheDocument();
    expect(screen.getByText('6')).toBeInTheDocument();
    expect(screen.getByText('57 access requests')).toBeInTheDocument();
  });

  it('keeps cached grants visible but disables writes while the next-page query is pending', async () => {
    let complete!: (value: ReturnType<typeof page>) => void;
    apiMocks.grants
      .mockResolvedValueOnce(page([activeGrant, diagnosticsGrant], 2, undefined, 'next-cursor'))
      .mockReturnValueOnce(new Promise(resolve => { complete = resolve; }));
    renderPage();
    const approve = await screen.findByRole('button', { name: 'Approve' });
    const revoke = screen.getByRole('button', { name: 'Revoke' });
    await waitFor(() => {
      expect(approve).toBeEnabled();
      expect(revoke).toBeEnabled();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Next' }));

    expect(await screen.findByText('Updating support grants…')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Approve' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Revoke' })).toBeDisabled();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('正在更新支持授权…')).toBeInTheDocument();
    await act(async () => complete(page([activeGrant, diagnosticsGrant])));
  });

  it('searches beyond the first 100 tenants and preserves a selection outside the current search page', async () => {
    const manyTenants: TenantAccount[] = Array.from({ length: 150 }, (_, index) => ({
      id: `tenant-${index + 1}`,
      name: `Tenant ${index + 1}`,
      status: 'Active',
      employees: 1,
      runnerCount: 0,
      version: 1,
      updatedAt: '2026-11-26T10:00:00Z'
    }));
    apiMocks.tenants.mockImplementation(async (query: { search?: string; limit?: number }) => {
      const search = query.search?.toLowerCase() ?? '';
      const matches = manyTenants.filter(tenant => tenant.name.toLowerCase().includes(search));
      const items = matches.slice(0, query.limit ?? 20);
      return {
        items,
        next_cursor: matches.length > items.length ? 'next-cursor' : null,
        snapshot_at: '2026-11-27T10:00:00Z',
        matched_total: matches.length,
        summary: { active: 150, suspended: 0, totalEmployees: 150, totalRunners: 0 }
      };
    });
    renderPage();
    const request = await screen.findByRole('button', { name: 'Request 30-minute read-only grant' });
    const selector = screen.getByRole('combobox', { name: 'Tenant' });
    fireEvent.mouseDown(selector);
    fireEvent.change(selector, { target: { value: '150' } });

    fireEvent.click(await screen.findByRole('option', { name: 'Tenant 150' }));
    fireEvent.change(screen.getByRole('textbox', { name: 'Tenant approval reference' }), { target: { value: 'approval-150' } });
    expect(request).toBeEnabled();
    expect(apiMocks.tenants).toHaveBeenCalledWith(expect.objectContaining({ search: '150', limit: 20 }));

    fireEvent.change(selector, { target: { value: 'no-match' } });
    await waitFor(() => expect(apiMocks.tenants).toHaveBeenCalledWith(expect.objectContaining({ search: 'no-match', limit: 20 })));
    expect(request).toBeEnabled();
    fireEvent.click(request);
    await waitFor(() => expect(apiMocks.createGrant).toHaveBeenCalledWith('tenant-150', 'approval-150', { idempotencyKey: 'support-write-intent' }));
  });

  it('localizes async tenant search empty feedback in both locales', async () => {
    apiMocks.tenants.mockResolvedValue({
      items: [], next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: 0,
      summary: { active: 0, suspended: 0, totalEmployees: 0, totalRunners: 0 }
    });
    renderPage();
    const selector = await screen.findByRole('combobox', { name: 'Tenant' });
    fireEvent.mouseDown(selector);
    fireEvent.change(selector, { target: { value: 'missing' } });

    expect(await screen.findByText('No matching tenants')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('没有匹配的租户')).toBeInTheDocument();
  });

  it('disables self-approval case-insensitively with a localized explanation', async () => {
    apiMocks.grants.mockResolvedValue(page([{ ...diagnosticsGrant, operatorId: 'OPERATOR-1' }]));
    renderPage();
    const approve = await screen.findByRole('button', { name: 'Approve' });
    expect(approve).toBeDisabled();
    expect(screen.getByText('The requester cannot approve their own support grant; another operator must approve it.')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('申请者不能批准自己的支持授权；需要另一位 Operator 批准。')).toBeInTheDocument();
  });

  it('derives Expired for pending and active grants and never counts expired access as active', async () => {
    apiMocks.grants.mockResolvedValue(page([
      { ...diagnosticsGrant, expiresAt: '2020-01-01T00:00:00Z' },
      { ...activeGrant, expiresAt: '2020-01-01T00:00:00Z' }
    ]));
    renderPage();
    await screen.findByRole('table');
    expect(within(screen.getByRole('table')).getAllByText('Expired')).toHaveLength(2);
    expect(screen.getByText('0 active support grants')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Revoke' })).toHaveLength(2);
  });

  it('keeps approval dialogs open on error and reuses the same intent on retry', async () => {
    apiMocks.grants.mockResolvedValue(page([diagnosticsGrant]));
    apiMocks.approveGrant.mockRejectedValue({ status: 409, code: 'INVALID_TRANSITION' });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve' }));
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Beta|Alpha/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Approve' }));
    expect(await within(dialog).findByText('This action is not valid for the current resource state. Refresh and try again.')).toBeInTheDocument();
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Approve' }));
    await waitFor(() => expect(apiMocks.approveGrant).toHaveBeenCalledTimes(2));
    expect(apiMocks.approveGrant.mock.calls[0]).toEqual(['grant-2', { idempotencyKey: 'support-write-intent' }]);
    expect(apiMocks.approveGrant.mock.calls[1]).toEqual(['grant-2', { idempotencyKey: 'support-write-intent' }]);
  });

  it('keeps revoke dialogs open on error and closes only after success', async () => {
    apiMocks.revokeGrant.mockRejectedValueOnce({ status: 409, code: 'INVALID_TRANSITION' }).mockResolvedValueOnce(undefined);
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Revoke' }));
    const dialog = screen.getByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Revoke' }));
    expect(await within(dialog).findByText('This action is not valid for the current resource state. Refresh and try again.')).toBeInTheDocument();
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Revoke' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(apiMocks.revokeGrant.mock.calls[0]).toEqual(['grant-1', { idempotencyKey: 'support-write-intent' }]);
  });

  it('shows lifecycle timestamps and full-width mobile actions', async () => {
    useMobileViewport();
    renderPage();
    expect(await screen.findByRole('button', { name: 'Revoke' })).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('en-US').dateTime(activeGrant.createdAt))).toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('en-US').dateTime(activeGrant.approvedAt))).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Revoke' })).toHaveStyle({ minHeight: '44px' });
  });

  it('separates request and history workspaces on mobile', async () => {
    useMobileViewport();
    renderPage(true, true, 'requests');
    expect(await screen.findByRole('heading', { name: 'Request tenant access' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Access requests' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Access requests' }));
    expect(await screen.findByRole('heading', { name: 'Access requests' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Request tenant access' })).not.toBeInTheDocument();
  });

  it('switches language while preserving tenant data and localizing scopes, counts and dates', async () => {
    apiMocks.grants.mockResolvedValue(page([activeGrant, diagnosticsGrant]));
    renderPage(false);
    expect(await screen.findByRole('heading', { name: 'Support Grants' })).toBeInTheDocument();
    expect(await screen.findByText('2 access requests')).toBeInTheDocument();
    expect(screen.getByText('Read-only')).toBeInTheDocument();
    expect(screen.getByText('Diagnostics')).toBeInTheDocument();
    expect(screen.getByText('Pending')).toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('en-US').dateTime(activeGrant.expiresAt))).toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('en-US').dateTime(diagnosticsGrant.expiresAt))).toBeInTheDocument();
    expect(screen.getByText('Alpha')).toBeInTheDocument();
    expect(screen.getByText('Beta')).toBeInTheDocument();

    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('heading', { level: 1, name: '支持授权' })).toBeInTheDocument();
    expect(screen.getByText('2 个访问请求')).toBeInTheDocument();
    expect(screen.getByText('只读')).toBeInTheDocument();
    expect(screen.getByText('诊断')).toBeInTheDocument();
    expect(screen.getByText('待处理')).toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('zh-CN').dateTime(activeGrant.expiresAt))).toBeInTheDocument();
    expect(screen.getByText(createOpsFormatter('zh-CN').dateTime(diagnosticsGrant.expiresAt))).toBeInTheDocument();
    expect(screen.getByText('Alpha')).toBeInTheDocument();
    expect(screen.getByText('Beta')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });

  it('does not render grant write controls for a read-only session', async () => {
    renderPage(false);
    expect(await screen.findByText('Read-only session: support grant writes are unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request 30-minute read-only grant' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Revoke' })).not.toBeInTheDocument();
  });

  it('does not request tenants without tenants.read and falls back to grant tenant IDs', async () => {
    renderPage(false, false);

    expect(await screen.findByText('tenant-b')).toBeInTheDocument();
    expect(apiMocks.tenants).not.toHaveBeenCalled();
  });
});
