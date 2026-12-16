import { act, render, screen, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { AppThemeProvider, designTokens } from '@regent/ui-shared';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OverviewPage } from './OverviewPage';
import i18n from '../lib/i18n';
import { statusTimestamp } from '../test/statusFixtures';

const apiMocks = vi.hoisted(() => ({
  tenants: vi.fn(), grants: vi.fn(), status: vi.fn(), operationalStatus: vi.fn(), alerts: vi.fn(), backups: vi.fn(), backupCoverage: vi.fn()
}));
vi.mock('../lib/api', () => ({ api: apiMocks }));

const tenants = [
  { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1 },
  { id: 'tenant-b', name: 'Beta', status: 'Suspended', employees: 4, runnerCount: 2 }
];
const grants = [
  { id: 'grant-1', tenantId: 'tenant-a', operatorId: 'operator-1', scope: 'read-only', expiresAt: '2099-11-25T11:00:00Z', status: 'Active', createdAt: '2026-11-26T10:00:00Z' },
  { id: 'grant-2', tenantId: 'tenant-a', operatorId: 'operator-1', scope: 'diagnostics', expiresAt: '2099-11-25T11:00:00Z', status: 'Pending', createdAt: '2026-11-26T10:00:00Z' }
];
const deploymentProfile = {
  deployment_id: 'deployment-server', environment: 'staging-server', build_version: 'build-server',
  operations_storage: 'json_files' as const, read_at: statusTimestamp(-10)
};
const operationalStatus = {
  overall_status: 'Operational', snapshot_at: statusTimestamp(-10), last_refreshed_at: statusTimestamp(-5),
  generated_at: statusTimestamp(), checked_at: statusTimestamp(-10), deployment_profile: deploymentProfile,
  components: [{ name: 'api', status: 'Operational', latencyMs: 12, checkedAt: statusTimestamp(-10), message: '' }],
  incidents: []
};
const backupProfile = {
  id: 'profile-1', deploymentId: 'deployment-server', enabled: true, components: 'postgres', retentionDays: 7,
  postgresFull: true, postgresPitr: false, rustFs: false, keyVault: false, offsite: false, restoreDrills: false,
  schedule: 'daily', targetRef: '', version: 1
};

function renderPage(client = new QueryClient({ defaultOptions: { queries: { retry: false } } })) {
  return { client, ...render(<QueryClientProvider client={client}><MemoryRouter><AppThemeProvider><OverviewPage operatorId="operator-1" /></AppThemeProvider></MemoryRouter></QueryClientProvider>) };
}

function card(testId: string) {
  return screen.getByTestId(testId).querySelector('.MuiCard-root') as HTMLElement;
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.tenants.mockResolvedValue({ items: tenants, next_cursor: null, snapshot_at: statusTimestamp(-10), matched_total: 2,
    summary: { active: 1, suspended: 1, totalEmployees: 6, totalRunners: 3 } });
  apiMocks.grants.mockResolvedValue({ items: grants, next_cursor: null, snapshot_at: statusTimestamp(-10), matched_total: 2,
    summary: { pending: 1, active: 1, expired: 0, revoked: 0, total: 2 } });
  apiMocks.operationalStatus.mockResolvedValue(operationalStatus);
  apiMocks.alerts.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: statusTimestamp(-10), matched_total: 0, truncated: false });
  apiMocks.backups.mockResolvedValue([backupProfile]);
  apiMocks.backupCoverage.mockResolvedValue({ profileId: 'profile-1', enabled: true, status: 'unverified', enabledComponents: ['postgres'],
    lastSuccessfulAt: statusTimestamp(-10), lastSuccessfulSnapshotAt: statusTimestamp(-10), lastVerifiedFullRestoreAt: null,
    snapshotAt: statusTimestamp(-10), effectiveRpoMinutes: 60, effectiveRtoMinutes: null, targetRpoMinutes: 60, targetRtoMinutes: 120,
    rpoStatus: 'measured', rtoStatus: 'unverified', evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null });
});

describe('OverviewPage', () => {
  it('uses only authenticated status and renders server-reported deployment fields in both locales', async () => {
    renderPage();
    expect(await screen.findByText('deployment-server')).toBeInTheDocument();
    expect(screen.getByText('staging-server')).toBeInTheDocument();
    expect(screen.getByText('build-server')).toBeInTheDocument();
    expect(screen.getByText('JSON files (Operations only)')).toBeInTheDocument();
    expect(apiMocks.operationalStatus).toHaveBeenCalledTimes(1);
    expect(apiMocks.alerts).toHaveBeenCalledWith({ limit: 100, sort: 'updatedAt', direction: 'desc' });
    expect(apiMocks.status).not.toHaveBeenCalled();
    expect(screen.queryByText(/SQLite|local files|no containers/i)).not.toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('deployment-server')).toBeInTheDocument();
    expect(screen.getByText('JSON 文件（仅限运营）')).toBeInTheDocument();
    expect(screen.queryByText(/SQLite|本地文件|无容器/)).not.toBeInTheDocument();
  });

  it('labels browser load time when a response has no snapshot timestamp', async () => {
    apiMocks.alerts.mockResolvedValue({ items: [], next_cursor: null, snapshot_at: null, matched_total: 0, truncated: false });
    apiMocks.backupCoverage.mockResolvedValue({ profileId: 'profile-1', enabled: true, status: 'unverified', enabledComponents: ['postgres'],
      rpoStatus: 'measured', rtoStatus: 'unverified', effectiveRtoMinutes: null, evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null });
    renderPage();
    expect(await within(card('overview-alerts')).findByText(/^Loaded:/)).toBeInTheDocument();
    expect(within(card('overview-alerts')).queryByText(/^Snapshot:/)).not.toBeInTheDocument();
    expect(await within(card('overview-backups')).findByText(/^Loaded:/)).toBeInTheDocument();
  });

  it('renders nullable deployment fields as Unknown', async () => {
    apiMocks.operationalStatus.mockResolvedValue({ ...operationalStatus, deployment_profile: {
      deployment_id: null, environment: 'production', build_version: null, operations_storage: 'json_files', read_at: statusTimestamp()
    } });
    renderPage();
    expect(await screen.findByText('production')).toBeInTheDocument();
    expect(screen.getAllByText('Unknown')).toHaveLength(2);
    expect(screen.queryByText('0')).not.toBeInTheDocument();
  });

  it('retains cached alerts with stale warning and non-green tone after background failure', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(['ops', 'operator-1', 'alerts'], { items: [], next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 0, truncated: false });
    apiMocks.alerts.mockRejectedValue({ status: 503 });
    renderPage(client);
    expect((await within(card('overview-alerts')).findAllByText('Stale')).length).toBeGreaterThan(0);
    expect(within(card('overview-alerts')).getByText('0 active alerts')).toBeInTheDocument();
    expect(card('overview-alerts')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('uses global summaries rather than loaded rows and preserves valid zero', async () => {
    apiMocks.tenants.mockResolvedValue({ items: tenants, next_cursor: 'next', snapshot_at: statusTimestamp(), matched_total: 49,
      summary: { active: 42, suspended: 7, totalEmployees: 1000, totalRunners: 88 } });
    apiMocks.grants.mockResolvedValue({ items: grants, next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 57,
      summary: { pending: 0, active: 34, expired: 5, revoked: 6, total: 57 } });
    renderPage();
    expect(await screen.findByText('49 tenants')).toBeInTheDocument();
    expect(screen.getByText('0 pending approvals')).toBeInTheDocument();
    expect(screen.getByText('34 active support grants')).toBeInTheDocument();
    expect(screen.getByText('Employees · 1,000 · Runners · 88')).toBeInTheDocument();
    expect(card('overview-approvals')).toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('renders missing summaries as unavailable, never zero', async () => {
    apiMocks.tenants.mockResolvedValue({ items: tenants, next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 2 });
    apiMocks.grants.mockResolvedValue({ items: grants, next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 2 });
    renderPage();
    expect(await screen.findAllByText('Summary unavailable')).toHaveLength(4);
    expect(screen.queryByText('0 pending approvals')).not.toBeInTheDocument();
    expect(screen.queryByText('2 tenants')).not.toBeInTheDocument();
    expect(card('overview-approvals')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
    expect(card('overview-approvals')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.warning}` });
  });

  it('uses an unknown tone for an invalid grant summary instead of validated zero', async () => {
    apiMocks.grants.mockResolvedValue({ items: grants, next_cursor: null, snapshot_at: statusTimestamp(), matched_total: 2,
      summary: { pending: -1, active: 1, expired: 0, revoked: 0, total: 2 } });
    renderPage();
    expect(await screen.findAllByText('Summary unavailable')).toHaveLength(2);
    expect(screen.queryByText('0 pending approvals')).not.toBeInTheDocument();
    expect(card('overview-approvals')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
    expect(card('overview-approvals')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.warning}` });
  });

  it('keeps a 403 request-scoped and never falls back to public status', async () => {
    apiMocks.operationalStatus.mockRejectedValue({ status: 403, message: 'private detail' });
    renderPage();
    expect((await screen.findAllByText('Permission denied. You do not have access to this operation.')).length).toBeGreaterThan(0);
    expect(screen.queryByText(/private detail/)).not.toBeInTheDocument();
    expect(apiMocks.status).not.toHaveBeenCalled();
    expect(card('overview-platform')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('retains cached status with a stale warning and suppresses green after background failure', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(['ops', 'operator-1', 'status'], operationalStatus);
    apiMocks.operationalStatus.mockRejectedValue({ status: 503 });
    renderPage(client);
    expect((await screen.findAllByText('Stale / unknown')).length).toBeGreaterThan(0);
    expect(screen.getAllByText('The service is temporarily unavailable. Please try again later.')).toHaveLength(2);
    expect(card('overview-platform')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('suppresses healthy tone for an old snapshot', async () => {
    apiMocks.operationalStatus.mockResolvedValue({ ...operationalStatus, snapshot_at: '2026-01-01T00:00:00Z' });
    renderPage();
    expect((await screen.findAllByText('Stale / unknown')).length).toBeGreaterThan(0);
    expect(card('overview-platform')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('counts only confirmed degraded or down components as unhealthy and shows unknown separately', async () => {
    apiMocks.operationalStatus.mockResolvedValue({ ...operationalStatus, components: [
      { name: 'api', status: 'Operational', latencyMs: 12, checkedAt: statusTimestamp(-10), message: '' },
      { name: 'worker', status: 'Degraded', latencyMs: 12, checkedAt: statusTimestamp(-10), message: '' },
      { name: 'database', status: 'Down', latencyMs: null, checkedAt: statusTimestamp(-10), message: '' },
      { name: 'cache', status: 'Unknown', latencyMs: null, checkedAt: null, message: '' }
    ] });
    renderPage();
    const platform = card('overview-platform');
    expect(await within(platform).findByText('4 components')).toBeInTheDocument();
    expect(within(platform).getByText('Unhealthy components: 2')).toBeInTheDocument();
    expect(within(platform).getByText('Components with unknown status: 1')).toBeInTheDocument();
    expect(within(platform).queryByText('Unhealthy components: 3')).not.toBeInTheDocument();
  });

  it('labels an incomplete zero-alert page without implying global zero', async () => {
    apiMocks.alerts.mockResolvedValue({ items: [], next_cursor: 'next', snapshot_at: statusTimestamp(), matched_total: 4, truncated: false });
    renderPage();
    expect(await screen.findByText('0 active alerts on loaded pages')).toBeInTheDocument();
    expect(screen.getByText('No active alerts on the loaded page; remaining matches are not loaded.')).toBeInTheDocument();
    expect(screen.queryByText('0 active alerts')).not.toBeInTheDocument();
    expect(card('overview-alerts')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('shows the highest loaded alert without claiming global completeness', async () => {
    const base = { tenantId: 'tenant-a', serviceName: 'api', sloName: 'availability', fingerprint: 'fp', message: '', runbook: '', traceId: null,
      owner: 'SRE', createdAt: statusTimestamp(-60), acknowledgedAt: null, resolvedAt: null, acknowledgedBy: null, resolution: null,
      resolvedBy: null, sloVersion: 1, recoveryObserved: false, revision: 1, history: [] };
    apiMocks.alerts.mockResolvedValue({ items: [
      { ...base, id: 'low', level: 'L1', status: 'Firing', updatedAt: statusTimestamp(-5) },
      { ...base, id: 'high', level: 'L4', status: 'Firing', updatedAt: statusTimestamp(-30) }
    ], next_cursor: 'next', snapshot_at: statusTimestamp(), matched_total: 20, truncated: false });
    renderPage();
    expect(await screen.findByText('2 active alerts on loaded pages')).toBeInTheDocument();
    expect(screen.getByText('Level · Level 4 · availability')).toBeInTheDocument();
  });

  it('does not request coverage when no backup profile exists', async () => {
    apiMocks.backups.mockResolvedValue([]);
    renderPage();
    expect(await screen.findByText('Not configured')).toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
  });

  it('requires an explicit selection for multiple profiles and never requests the first', async () => {
    apiMocks.backups.mockResolvedValue([
      { ...backupProfile, id: 'first' },
      { ...backupProfile, id: 'second' }
    ]);
    renderPage();
    expect(await screen.findByText('Selection required')).toBeInTheDocument();
    expect(within(card('overview-backups')).getByRole('link', { name: /Backups/ })).toHaveAttribute('href', '/backups');
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
  });

  it('rejects a sole backup profile from another deployment without preserving its id in the link', async () => {
    apiMocks.backups.mockResolvedValue([{ ...backupProfile, deploymentId: 'other-deployment' }]);
    renderPage();
    expect(await screen.findByText('Deployment mismatch')).toBeInTheDocument();
    expect(screen.getByText(/belongs to deployment other-deployment, but the authenticated deployment is deployment-server/)).toBeInTheDocument();
    expect(within(card('overview-backups')).getByRole('link', { name: /Backups/ })).toHaveAttribute('href', '/backups');
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
    expect(card('overview-backups')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('renders profile-list failure as an error, not Not configured', async () => {
    apiMocks.backups.mockRejectedValue({ status: 503 });
    renderPage();
    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.queryByText('Not configured')).not.toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
  });

  it('uses RTO coverage and preserves the sole profile context in the link', async () => {
    apiMocks.backupCoverage.mockResolvedValue({ profileId: 'profile-1', enabled: true, status: 'covered', enabledComponents: ['postgres'],
      lastSuccessfulAt: statusTimestamp(), lastSuccessfulSnapshotAt: statusTimestamp(), snapshotAt: statusTimestamp(),
      effectiveRpoMinutes: 0, effectiveRtoMinutes: 121, targetRpoMinutes: 60, targetRtoMinutes: 120,
      lastVerifiedFullRestoreAt: statusTimestamp(), rpoStatus: 'measured', rtoStatus: 'missed',
      evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null });
    renderPage();
    expect(await screen.findByText('Profile: profile-1')).toBeInTheDocument();
    expect(within(card('overview-backups')).getByRole('link', { name: /Backups/ })).toHaveAttribute('href', '/backups?profileId=profile-1');
    expect(card('overview-backups')).toHaveStyle({ borderLeft: `2px solid ${designTokens.color.error}` });
  });

  it('keeps the backup card non-green when manifest-only verification has no measured RTO', async () => {
    renderPage();
    expect(await within(card('overview-backups')).findByText('Unverified')).toBeInTheDocument();
    expect(within(card('overview-backups')).getByText('RTO evidence: Not measured')).toBeInTheDocument();
    expect(card('overview-backups')).toHaveStyle({ borderLeft: `2px solid ${designTokens.color.warning}` });
    expect(card('overview-backups')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('keeps offsite uncertainty warning even when local RPO is missed', async () => {
    apiMocks.backupCoverage.mockResolvedValue({
      profileId: 'profile-1', enabled: true, status: 'missed', enabledComponents: ['postgres'],
      lastSuccessfulSnapshotAt: statusTimestamp(-5), lastVerifiedFullRestoreAt: statusTimestamp(-5), snapshotAt: statusTimestamp(),
      effectiveRpoMinutes: 61, targetRpoMinutes: 60, effectiveRtoMinutes: 120, targetRtoMinutes: 120,
      rpoStatus: 'missed', rtoStatus: 'measured', evidenceScope: 'local', offsiteStatus: 'unverified', lastOffsiteVerifiedAt: null
    });
    renderPage();
    expect(await within(card('overview-backups')).findByText('Unverified')).toBeInTheDocument();
    expect(card('overview-backups')).toHaveStyle({ borderLeft: `2px solid ${designTokens.color.warning}` });
    expect(card('overview-backups')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.error}` });
    expect(card('overview-backups')).not.toHaveStyle({ borderLeft: `2px solid ${designTokens.color.success}` });
  });

  it('orders cards, provides canonical links and full-width 44px mobile link targets', async () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 500 });
    renderPage();
    await screen.findByText('deployment-server');
    expect(screen.getAllByRole('heading', { level: 2 }).filter(node => node.classList.contains('MuiTypography-h3')).map(node => node.textContent)).toEqual([
      'Deployment profile', 'Platform health topology', 'Overall status', 'Active alerts', 'Pending approvals', 'Backup coverage', 'Tenants'
    ]);
    expect(screen.getByRole('link', { name: /Platform/ })).toHaveAttribute('href', '/platform#incidents');
    expect(screen.getByRole('link', { name: /Observability/ })).toHaveAttribute('href', '/observability#alerts');
    for (const testId of ['overview-platform', 'overview-alerts', 'overview-approvals', 'overview-backups', 'overview-tenants']) {
      expect(screen.getByTestId(testId).parentElement).toHaveClass('MuiGrid-grid-xs-12');
      for (const link of within(screen.getByTestId(testId)).getAllByRole('link')) expect(link).toHaveStyle({ minHeight: '44px', width: '100%' });
    }
    expect(screen.queryByRole('link', { name: /Resources/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Capacity/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Incidents/i })).not.toBeInTheDocument();
    expect(screen.getByText(/Capacity card, resources link and dedicated incidents route are deferred/)).toBeInTheDocument();
  });
});
