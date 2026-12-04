import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { AppThemeProvider } from '@regent/ui-shared';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TenantsPage } from './TenantsPage';
import { TenantDetailPage } from './TenantDetailPage';
import i18n from '../lib/i18n';
import { opsQueryKeys } from '../lib/queryKeys';
import type { OpsListQuery, TenantAccount } from '../lib/api';

const apiMocks = vi.hoisted(() => ({ tenants: vi.fn(), tenantDetail: vi.fn(), setTenantStatus: vi.fn() }));
vi.mock('../lib/api', () => ({ api: apiMocks, createWriteIntent: () => ({ idempotencyKey: 'tenant-write-intent' }) }));

const tenant: TenantAccount = {
  id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1,
  version: 3, statusReason: 'Provisioned', updatedAt: '2026-11-26T10:00:00Z'
};

function page(items: TenantAccount[], matchedTotal = items.length, summary = {
  active: items.filter(tenant => tenant.status === 'Active').length,
  suspended: items.filter(tenant => tenant.status === 'Suspended').length,
  totalEmployees: items.reduce((total, tenant) => total + tenant.employees, 0),
  totalRunners: items.reduce((total, tenant) => total + tenant.runnerCount, 0)
}) {
  return { items, next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: matchedTotal, summary };
}

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname}{location.search}</output>;
}

function renderPage(canWrite = true, entry = '/tenants', client = new QueryClient({ defaultOptions: { queries: { retry: false } } })) {
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[entry]}>
        <AppThemeProvider><LocationProbe /><TenantsPage operatorId="operator-1" canWrite={canWrite} /></AppThemeProvider>
      </MemoryRouter>
    </QueryClientProvider>
  );
}

function renderDrilldown(entry: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[entry]}>
        <AppThemeProvider>
          <LocationProbe />
          <Routes>
            <Route path="/tenants" element={<TenantsPage operatorId="operator-1" canWrite={false} />} />
            <Route path="/tenants/:tenantId" element={<TenantDetailPage operatorId="operator-1" canReadSupport />} />
          </Routes>
        </AppThemeProvider>
      </MemoryRouter>
    </QueryClientProvider>
  );
}

function useMobileViewport() {
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 390 });
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.tenants.mockResolvedValue(page([tenant]));
  apiMocks.tenantDetail.mockResolvedValue({ account: tenant, supportGrants: [], recentAuditEvents: [] });
  apiMocks.setTenantStatus.mockResolvedValue({ ...tenant, status: 'Suspended', version: 4 });
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
});

describe('TenantsPage', () => {
  it('requires a reason and sends the versioned payload with a stable write intent', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Suspend' }));
    expect(apiMocks.setTenantStatus).not.toHaveBeenCalled();

    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Alpha/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }));
    expect(within(dialog).getByText('Enter a reason for the status change.')).toBeInTheDocument();
    expect(apiMocks.setTenantStatus).not.toHaveBeenCalled();

    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Reason for status change' }), { target: { value: 'Security review' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }));
    await waitFor(() => expect(apiMocks.setTenantStatus).toHaveBeenCalledWith(
      'tenant-a', 'Suspended', 'Security review', 3,
      { idempotencyKey: 'tenant-write-intent', ifMatch: '"3"' }
    ));
  });

  it('keeps the dialog open on 412 and offers localized version recovery', async () => {
    apiMocks.setTenantStatus.mockRejectedValue({ status: 412, code: 'VERSION_CONFLICT' });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Suspend' }));
    const dialog = screen.getByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Reason for status change' }), { target: { value: 'Security review' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }));

    expect(await within(dialog).findByText('The resource version changed. Refresh the latest version and try again.')).toBeInTheDocument();
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(apiMocks.tenantDetail).toHaveBeenCalledWith('tenant-a'));
  });

  it('prevents duplicate suspension submissions while the mutation is pending', async () => {
    let complete!: (value: TenantAccount) => void;
    apiMocks.setTenantStatus.mockReturnValue(new Promise<TenantAccount>(resolve => { complete = resolve; }));
    renderPage();
    const suspend = await screen.findByRole('button', { name: 'Suspend' });
    fireEvent.click(suspend);
    const dialog = screen.getByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Reason for status change' }), { target: { value: 'Security review' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }));
    await waitFor(() => expect(suspend).toBeDisabled());
    fireEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }));
    expect(apiMocks.setTenantStatus).toHaveBeenCalledOnce();
    await act(async () => complete({ ...tenant, status: 'Suspended', version: 4 }));
  });

  it('backs search, status, sort and page state with the URL and server query', async () => {
    apiMocks.tenants.mockImplementation(async (query: OpsListQuery) => {
      const items = [tenant, { ...tenant, id: 'tenant-b', name: 'Beta', status: 'Suspended' }]
        .filter(item => !query.search || item.name.toLowerCase().includes(query.search.toLowerCase()))
        .filter(item => !query.status || item.status === query.status);
      return page(items);
    });
    renderPage(false, '/tenants?search=alp&status=Active&sort=updatedAt&direction=desc&page=1');
    expect(await screen.findByText('Alpha')).toBeInTheDocument();
    expect(apiMocks.tenants).toHaveBeenCalledWith(expect.objectContaining({ search: 'alp', status: 'Active', sort: 'updatedAt', direction: 'desc' }));

    fireEvent.change(screen.getByRole('textbox', { name: 'Search tenants' }), { target: { value: 'beta' } });
    await waitFor(() => expect(apiMocks.tenants).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'beta', status: 'Active' })));
    expect(screen.getByTestId('location')).toHaveTextContent('search=beta');
    expect(screen.getByTestId('location')).toHaveTextContent('page=1');
  });

  it('renders full-width mobile actions and tenant detail navigation', async () => {
    useMobileViewport();
    expect(window.innerWidth).toBe(390);
    renderPage();
    const suspend = await screen.findByRole('button', { name: 'Suspend' });
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(suspend).toHaveStyle({ minHeight: '44px', width: '100%' });
    fireEvent.click(screen.getByRole('button', { name: 'View details' }));
    expect(screen.getByTestId('location')).toHaveTextContent('/tenants/tenant-a?returnTo=');
  });

  it('uses global summary metrics instead of current-page rows', async () => {
    apiMocks.tenants.mockResolvedValue(page([tenant], 1, {
      active: 42, suspended: 7, totalEmployees: 1000, totalRunners: 88
    }));
    renderPage(false);

    expect(await screen.findByText('42')).toBeInTheDocument();
    expect(screen.getByText('7')).toBeInTheDocument();
    expect(screen.getByText('1,000')).toBeInTheDocument();
    expect(screen.getByText('88')).toBeInTheDocument();
    expect(screen.getByText('1 matching · 1 on this page')).toBeInTheDocument();
  });

  it('keeps cached rows visible but disables writes while a filter query is pending', async () => {
    let complete!: (value: ReturnType<typeof page>) => void;
    apiMocks.tenants
      .mockResolvedValueOnce(page([tenant]))
      .mockReturnValueOnce(new Promise(resolve => { complete = resolve; }));
    renderPage();
    const suspend = await screen.findByRole('button', { name: 'Suspend' });
    await waitFor(() => expect(suspend).toBeEnabled());

    fireEvent.change(screen.getByRole('textbox', { name: 'Search tenants' }), { target: { value: 'alp' } });

    expect(await screen.findByText('Updating tenant list…')).toBeInTheDocument();
    expect(screen.getByText('Alpha')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Suspend' })).toBeDisabled();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('正在更新租户列表…')).toBeInTheDocument();
    await act(async () => complete(page([tenant])));
  });

  it.each(['desktop', 'mobile'] as const)('restores the full filtered and paginated list URL after %s drill-down', async viewport => {
    if (viewport === 'mobile') useMobileViewport();
    const listUrl = '/tenants?search=alp&status=Active&sort=updatedAt&direction=desc&cursor=current&previous=&previous=prior&page=3';
    renderDrilldown(listUrl);

    if (viewport === 'mobile') {
      fireEvent.click(await screen.findByRole('button', { name: 'View details' }));
    } else {
      const link = await screen.findByRole('link', { name: 'Alpha' });
      const href = link.getAttribute('href') ?? '';
      expect(new URL(href, 'https://regent.invalid').searchParams.get('returnTo')).toBe(listUrl);
      fireEvent.click(link);
    }

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Back to tenants' }));
    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(listUrl));
  });

  it('preserves stale cached tenant data with retry after a refresh failure', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData([...opsQueryKeys.tenants('operator-1'), { search: '', status: '', sort: 'name', direction: 'asc', cursor: undefined }], page([tenant]));
    apiMocks.tenants.mockRejectedValue({ status: 503 });
    renderPage(false, '/tenants', client);

    expect(await screen.findByText('Alpha')).toBeInTheDocument();
    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
  });

  it('renders permission-denied guidance for a 403 response', async () => {
    apiMocks.tenants.mockRejectedValue({ status: 403, message: 'Request failed: 403' });
    renderPage();
    expect(await screen.findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
  });

  it('does not render tenant write controls for a read-only session', async () => {
    renderPage(false);
    expect(await screen.findByText('Read-only session: tenant status changes are unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Suspend' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Alpha' })).toHaveAttribute('href', expect.stringContaining('/tenants/tenant-a?returnTo='));
  });

  it('switches mounted business copy and document language without translating tenant data', async () => {
    renderPage(false);
    expect(await screen.findByRole('heading', { name: 'Tenants' })).toBeInTheDocument();
    expect(within(screen.getByRole('table')).getByText('Active')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('heading', { level: 1, name: '租户账户' })).toBeInTheDocument();
    expect(screen.getByText('只读会话：无法修改租户状态。')).toBeInTheDocument();
    expect(screen.getByText('Alpha')).toBeInTheDocument();
    expect(within(screen.getByRole('table')).getByText('活跃')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });

  it('localizes confirmation and recovery copy while preserving the raw status payload', async () => {
    renderPage();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    fireEvent.click(await screen.findByRole('button', { name: '暂停' }));
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/暂停 Alpha/)).toBeInTheDocument();
    fireEvent.change(within(dialog).getByRole('textbox', { name: '状态变更原因' }), { target: { value: '安全复核' } });
    fireEvent.click(within(dialog).getByRole('button', { name: '暂停' }));
    await waitFor(() => expect(apiMocks.setTenantStatus).toHaveBeenCalledWith(
      'tenant-a', 'Suspended', '安全复核', 3,
      { idempotencyKey: 'tenant-write-intent', ifMatch: '"3"' }
    ));
  });
});
