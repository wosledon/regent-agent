import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { AppThemeProvider } from '@regent/ui-shared';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { TenantDetailPage } from './TenantDetailPage';
import i18n from '../lib/i18n';

const apiMocks = vi.hoisted(() => ({ tenantDetail: vi.fn() }));
vi.mock('../lib/api', () => ({ api: apiMocks }));

const account = {
  id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1,
  version: 3, statusReason: null, updatedAt: '2026-11-26T10:00:00Z'
};

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname}{location.search}</output>;
}

function renderDetail(entry: string | { pathname: string; search?: string; state?: unknown }, canReadAudit = true, canReadSupport = true) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[entry]}>
        <AppThemeProvider><LocationProbe /><TenantDetailPage operatorId="operator-1" canReadAudit={canReadAudit} canReadSupport={canReadSupport} /></AppThemeProvider>
      </MemoryRouter>
    </QueryClientProvider>
  );
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  apiMocks.tenantDetail.mockReset();
  apiMocks.tenantDetail.mockResolvedValue({ account, supportGrants: [], recentAuditEvents: [] });
});

describe('TenantDetailPage return navigation', () => {
  it('returns to the validated tenant-list URL from the query parameter', async () => {
    const returnTo = '/tenants?search=alp&status=Active&sort=updatedAt&direction=desc&cursor=current&previous=&page=3';
    renderDetail(`/tenants/tenant-a?returnTo=${encodeURIComponent(returnTo)}`);

    fireEvent.click(await screen.findByRole('button', { name: 'Back to tenants' }));
    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(returnTo));
  });

  it('uses safe router state when the query parameter is absent', async () => {
    const returnTo = '/tenants?status=Suspended&page=2';
    renderDetail({ pathname: '/tenants/tenant-a', state: { returnTo } });

    fireEvent.click(await screen.findByRole('button', { name: 'Back to tenants' }));
    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(returnTo));
  });

  it('falls back to /tenants for an external return URL', async () => {
    renderDetail(`/tenants/tenant-a?returnTo=${encodeURIComponent('https://evil.example/tenants')}`);

    fireEvent.click(await screen.findByRole('button', { name: 'Back to tenants' }));
    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/tenants'));
    expect(screen.getByTestId('location')).not.toHaveTextContent('evil.example');
  });

  it('shows localized permission denied instead of misleading empty operations for non-audit readers', async () => {
    renderDetail('/tenants/tenant-a', false);

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    expect(screen.getByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(screen.queryByText('Recent operations')).not.toBeInTheDocument();
    expect(screen.queryByText('No operations yet')).not.toBeInTheDocument();

    await i18n.changeLanguage('zh-CN');
    expect(screen.getByText('权限不足，无法执行此操作。')).toBeInTheDocument();
    expect(screen.queryByText('最近运营操作')).not.toBeInTheDocument();
  });

  it('shows localized permission denied instead of support grant history for non-support readers', async () => {
    apiMocks.tenantDetail.mockResolvedValue({
      account,
      supportGrants: [{
        id: 'grant-private', tenantId: 'tenant-a', operatorId: 'operator-private', scope: 'diagnostics',
        expiresAt: '2026-11-26T11:00:00Z', status: 'Active', createdAt: '2026-11-26T10:00:00Z'
      }],
      recentAuditEvents: []
    });
    renderDetail('/tenants/tenant-a', true, false);

    expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument();
    expect(screen.getByText('Support grant history')).toBeInTheDocument();
    expect(screen.getByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Support grant history' })).not.toBeInTheDocument();
    expect(screen.queryByText('grant-private')).not.toBeInTheDocument();
    expect(screen.queryByText('No support grants')).not.toBeInTheDocument();
    expect(screen.queryByText('Support grant history for this tenant will appear here.')).not.toBeInTheDocument();

    await i18n.changeLanguage('zh-CN');
    expect(screen.getByText('支持授权历史')).toBeInTheDocument();
    expect(screen.getByText('权限不足，无法执行此操作。')).toBeInTheDocument();
    expect(screen.queryByText('暂无支持授权')).not.toBeInTheDocument();
    expect(screen.queryByText('此租户的支持授权历史会显示在这里。')).not.toBeInTheDocument();
  });

  it('renders non-empty snake_case audit summaries and only the reason-recorded indicator', async () => {
    apiMocks.tenantDetail.mockResolvedValue({
      account,
      supportGrants: [],
      recentAuditEvents: [{
        id: 'audit-1',
        operator_id: 'operator-42',
        action: 'tenant.status_changed',
        target: 'tenant-a',
        tenant_id: 'tenant-a',
        created_at: '2026-11-25T10:00:00Z',
        request_id: 'request-1',
        before_status: 'Active',
        after_status: 'Suspended',
        reason_recorded: true,
        reason: 'raw reason must never render'
      }]
    });
    renderDetail('/tenants/tenant-a');

    const table = await screen.findByRole('table', { name: 'Recent operations' });
    expect(within(table).getByText('tenant.status_changed')).toBeInTheDocument();
    expect(within(table).getByText('operator-42')).toBeInTheDocument();
    expect(within(table).getByText('tenant-a')).toBeInTheDocument();
    expect(within(table).getByText('request-1')).toBeInTheDocument();
    expect(within(table).getByText('Active → Suspended')).toBeInTheDocument();
    expect(within(table).getByRole('columnheader', { name: 'Reason recorded' })).toBeInTheDocument();
    expect(within(table).getByText('Yes')).toBeInTheDocument();
    expect(within(table).queryByText('raw reason must never render')).not.toBeInTheDocument();
  });
});
