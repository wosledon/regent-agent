import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { AppThemeProvider, designTokens } from '@regent/ui-shared';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { StatusPage } from './StatusPage';
import i18n from '../lib/i18n';
import { opsQueryKeys } from '../lib/queryKeys';
import { platformIncident, publicStatus, statusTimestamp } from '../test/statusFixtures';

const apiMocks = vi.hoisted(() => ({
  status: vi.fn(), operationalStatus: vi.fn(), incidents: vi.fn(), incident: vi.fn(),
  refreshStatus: vi.fn(), createIncident: vi.fn(), acknowledgeIncident: vi.fn(), resolveIncident: vi.fn()
}));
vi.mock('../lib/api', async () => {
  const actual = await vi.importActual<typeof import('../lib/api')>('../lib/api');
  return { ...actual, api: apiMocks };
});

function renderPage(canWrite: boolean, operational = true, entry = '/platform') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[entry]}><AppThemeProvider>
    <StatusPage operational={operational} canWrite={canWrite} operatorId="operator-1" />
  </AppThemeProvider></MemoryRouter></QueryClientProvider>);
}

function renderPublicPage(client?: QueryClient) {
  const queryClient = client ?? new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={queryClient}><MemoryRouter><AppThemeProvider><StatusPage /></AppThemeProvider></MemoryRouter></QueryClientProvider>);
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  const incident = platformIncident();
  apiMocks.status.mockResolvedValue(publicStatus({ incidents: [{
    id: incident.id, title: incident.title, severity: incident.severity, status: incident.status,
    message: incident.public_impact ?? '', startedAt: incident.startedAt, resolvedAt: null
  }] }));
  apiMocks.operationalStatus.mockResolvedValue({ ...publicStatus(), incidents: [incident] });
  apiMocks.incidents.mockResolvedValue({ items: [incident], next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 1, truncated: false });
  apiMocks.incident.mockResolvedValue(incident);
  apiMocks.refreshStatus.mockResolvedValue({ ...publicStatus(), incidents: [incident] });
  apiMocks.createIncident.mockResolvedValue(incident);
  apiMocks.acknowledgeIncident.mockResolvedValue({ ...incident, status: 'Acknowledged' });
  apiMocks.resolveIncident.mockResolvedValue({ ...incident, status: 'Resolved' });
});

describe('StatusPage', () => {
  it('renders nullable latency and check metadata as localized unknown', async () => {
    apiMocks.status.mockResolvedValue(publicStatus({
      snapshot_at: null,
      checked_at: null,
      components: [{ name: 'api-unknown', status: 'Unknown', latencyMs: null, checkedAt: null, message: '' }]
    }));
    renderPublicPage();
    const row = await screen.findByRole('row', { name: /api-unknown/ });
    expect(within(row).getAllByText('Unknown')).toHaveLength(3);
    expect(screen.getByText(/Health snapshot \(oldest check\): Unknown/)).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(screen.getByRole('row', { name: /api-unknown/ })).getAllByText('未知')).toHaveLength(3);
  });

  it('exposes the canonical incidents anchor and scrolls after content mounts', async () => {
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    renderPage(false, true, '/platform#incidents');
    await screen.findByRole('heading', { name: 'Published incidents' });
    expect(document.getElementById('incidents')).toBeInTheDocument();
    expect(scrollIntoView).toHaveBeenCalled();
  });

  it('keeps the anonymous public page read-only and localized', async () => {
    renderPublicPage();

    expect(await screen.findByRole('link', { name: 'Return to console' })).toHaveAttribute('href', '/');
    expect(apiMocks.operationalStatus).not.toHaveBeenCalled();
    expect(screen.queryByRole('button', { name: 'Publish incident' })).not.toBeInTheDocument();
    expect(await screen.findByText('API requests may be slower.')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('link', { name: '返回运营控制台' })).toHaveAttribute('href', '/');
    expect(screen.getByRole('heading', { level: 1, name: '平台状态' })).toBeInTheDocument();
  });

  it('shows snapshot, last real check and response generation times separately', async () => {
    renderPublicPage();

    expect(await screen.findByText(/Health snapshot \(oldest check\):/)).toHaveTextContent('2026');
    expect(screen.getByText(/Last real check:/)).toHaveTextContent('2026');
    expect(screen.getByText(/Response generated:/)).toHaveTextContent('2026');
    expect(screen.queryByText(/Last successful check:/)).not.toBeInTheDocument();
  });

  it('marks a failed background refresh as stale instead of healthy and keeps cached data', async () => {
    apiMocks.status.mockRejectedValue(new Error('offline'));
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(opsQueryKeys.publicStatus(), publicStatus({ incidents: [{
      id: 'cached', title: 'Cached incident', severity: 'SEV3', status: 'Open', message: 'Cached impact',
      startedAt: statusTimestamp(-60), resolvedAt: null
    }] }));
    renderPublicPage(client);

    expect(await screen.findByText('Stale / unknown')).toBeInTheDocument();
    expect(screen.getByText('Cached incident')).toBeInTheDocument();
    expect(screen.getByText(/Last real check:/)).toHaveTextContent('2026');
  });

  it('previews sanitized public impact and reuses a stable publish intent after errors', async () => {
    apiMocks.createIncident.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(platformIncident());
    renderPage(true);
    fireEvent.change(await screen.findByRole('textbox', { name: 'Incident title' }), { target: { value: 'Incident' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Incident internal message' }), { target: { value: 'Internal only detail' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Incident public impact' }), { target: { value: 'Public impact only' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Incident commander' }), { target: { value: 'Commander' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Incident owner' }), { target: { value: 'SRE' } });
    fireEvent.click(screen.getByRole('button', { name: 'Preview publication' }));

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('Public impact only')).toBeInTheDocument();
    expect(within(dialog).queryByText('Internal only detail')).not.toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm publication' }));
    await waitFor(() => expect(apiMocks.createIncident).toHaveBeenCalledTimes(1));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    const firstKey = apiMocks.createIncident.mock.calls[0][1].idempotencyKey;
    expect(apiMocks.createIncident.mock.calls[0][0]).toEqual({
      title: 'Incident', message: 'Internal only detail', public_impact: 'Public impact only',
      severity: 'SEV3', commander: 'Commander', owner: 'SRE'
    });

    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm publication' }));
    await waitFor(() => expect(apiMocks.createIncident).toHaveBeenCalledTimes(2));
    expect(apiMocks.createIncident.mock.calls[1][1].idempotencyKey).toBe(firstKey);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('requires resolution evidence and a SEV2 postmortem before closing', async () => {
    const incident = platformIncident({ severity: 'SEV2' });
    apiMocks.incidents.mockResolvedValue({ items: [incident], next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 1, truncated: false });
    apiMocks.resolveIncident.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce({ ...incident, status: 'Resolved' });
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: 'Resolve' }));

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Public impact: API requests may be slower/)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Confirm resolution' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Incident recovery conclusion' }), { target: { value: 'Recovered' } });
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Incident evidence reference' }), { target: { value: 'evidence://incident-1' } });
    expect(within(dialog).getByRole('button', { name: 'Confirm resolution' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Incident postmortem follow-up reference' }), { target: { value: 'postmortem://incident-1' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm resolution' }));
    await waitFor(() => expect(apiMocks.resolveIncident).toHaveBeenCalledTimes(1));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    const firstKey = apiMocks.resolveIncident.mock.calls[0][2].idempotencyKey;
    expect(apiMocks.resolveIncident.mock.calls[0].slice(0, 2)).toEqual(['incident-1', {
      resolution: 'Recovered', evidence_ref: 'evidence://incident-1', postmortem_ref: 'postmortem://incident-1'
    }]);

    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm resolution' }));
    await waitFor(() => expect(apiMocks.resolveIncident).toHaveBeenCalledTimes(2));
    expect(apiMocks.resolveIncident.mock.calls[1][2].idempotencyKey).toBe(firstKey);
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('opens incident details with timeline and acknowledges with a stable intent', async () => {
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: 'View details' }));
    const dialog = await screen.findByRole('dialog');
    expect(apiMocks.incident).toHaveBeenCalledWith('incident-1');
    expect(within(dialog).getByText('Incident timeline')).toBeInTheDocument();
    expect(within(dialog).getAllByText('Investigating elevated latency')).toHaveLength(2);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Acknowledge incident' }));
    await waitFor(() => expect(apiMocks.acknowledgeIncident).toHaveBeenCalledTimes(1));
    expect(apiMocks.acknowledgeIncident.mock.calls[0][0]).toBe('incident-1');
    expect(apiMocks.acknowledgeIncident.mock.calls[0][1].idempotencyKey).toEqual(expect.any(String));
  });

  it('uses mobile cards with full-width 44px incident actions', async () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 500 });
    expect(window.innerWidth).toBe(500);
    renderPage(true);
    fireEvent(window, new Event('resize'));
    const cards = await screen.findByTestId('status-mobile-operational-incidents');
    expect(within(cards).getByRole('button', { name: 'View details' })).toHaveStyle({ width: '100%', minHeight: '44px' });
    expect(within(cards).getByRole('button', { name: 'Acknowledge incident' })).toHaveStyle({ width: '100%', minHeight: '44px' });
  });

  it('derives operational incident tone from the full snapshot on a later cursor page', async () => {
    const resolved = platformIncident({ id: 'resolved-1', status: 'Resolved' });
    const active = platformIncident({ id: 'active-1', status: 'Open' });
    apiMocks.operationalStatus.mockResolvedValue({ ...publicStatus(), incidents: [resolved, active] });
    apiMocks.incidents.mockResolvedValue({ items: [resolved], next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 2, truncated: false });
    renderPage(true, true, '/platform?cursor=later&previous=first&page=2');

    const count = await screen.findByText('2 published incidents');
    await waitFor(() => expect(count.closest('.MuiCard-root')).toHaveStyle({ borderLeft: `2px solid ${designTokens.color.warning}` }));
    expect(screen.getByText('Page 2')).toBeInTheDocument();
  });

  it('uses error tone for SEV1 and warning tone for lower severity on public mobile cards', async () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 500 });
    apiMocks.status.mockResolvedValue(publicStatus({ incidents: [
      { id: 'sev-1', title: 'Critical outage', severity: 'SEV1', status: 'Open', message: 'Critical impact', startedAt: statusTimestamp(-60), resolvedAt: null },
      { id: 'sev-2', title: 'Degraded service', severity: 'SEV2', status: 'Open', message: 'Degraded impact', startedAt: statusTimestamp(-30), resolvedAt: null }
    ] }));
    renderPublicPage();
    fireEvent(window, new Event('resize'));
    const cards = await screen.findByTestId('status-mobile-incidents');
    expect(within(cards).getByText('Severity 1').closest('.MuiChip-root')).toHaveStyle({ color: designTokens.color.error });
    expect(within(cards).getByText('Severity 2').closest('.MuiChip-root')).toHaveStyle({ color: designTokens.color.warning });
  });

  it('hides platform write controls from a read-only operator', async () => {
    renderPage(false);
    expect(await screen.findByText('Read-only session: platform status writes are unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Refresh health' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Acknowledge incident' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Preview publication' })).not.toBeInTheDocument();
  });

  it('switches language while preserving domain data and localizing status display', async () => {
    apiMocks.status.mockResolvedValue(publicStatus({
      overall_status: 'Degraded',
      components: [{ name: 'Control Plane API', status: 'Operational', latencyMs: 250, checkedAt: statusTimestamp(), message: 'Healthy' }],
      incidents: [{ id: 'public-1', title: 'Degraded API', severity: 'SEV2', status: 'Open', message: 'Investigating', startedAt: statusTimestamp(-60), resolvedAt: null }]
    }));
    renderPublicPage();

    expect(await screen.findByText('Control Plane API')).toBeInTheDocument();
    expect(screen.getByText('Degraded API')).toBeInTheDocument();
    expect(screen.getByText('Operational')).toBeInTheDocument();
    expect(screen.getByText('Severity 2')).toBeInTheDocument();
    expect(screen.getByText('250 ms')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('Control Plane API')).toBeInTheDocument();
    expect(screen.getByText('正常')).toBeInTheDocument();
    expect(screen.getByText('严重级别 2')).toBeInTheDocument();
    expect(screen.getByText('250毫秒')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });
});
