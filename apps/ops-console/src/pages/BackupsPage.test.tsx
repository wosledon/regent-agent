import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { AppThemeProvider } from '@regent/ui-shared';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { BackupsPage } from './BackupsPage';
import type { BackupCoverage, BackupJob, BackupJobPage, BackupProfile, RestoreJob, RestoreJobPage, TenantAccount } from '../lib/api';
import i18n from '../lib/i18n';
import { opsQueryKeys } from '../lib/queryKeys';

const apiMocks = vi.hoisted(() => ({
  backups: vi.fn(), backupCoverage: vi.fn(), backupJobs: vi.fn(), restoreJobs: vi.fn(), tenants: vi.fn(), operationalStatus: vi.fn(),
  validateBackupProfile: vi.fn(), saveBackupProfile: vi.fn(), runBackup: vi.fn(), requestRestore: vi.fn(), approveRestore: vi.fn(),
  createWriteIntent: vi.fn()
}));
vi.mock('../lib/api', () => ({ api: apiMocks, createWriteIntent: apiMocks.createWriteIntent }));

const profile: BackupProfile = {
  id: 'default', deploymentId: 'custom-deployment', enabled: true,
  components: 'postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills', retentionDays: 73,
  postgresFull: true, postgresPitr: true, rustFs: true, keyVault: true,
  offsite: true, restoreDrills: true, schedule: 'weekly', targetRef: 'offsite://target', version: 9
};
const coverage: BackupCoverage = {
  profileId: 'default', enabled: true, status: 'unverified', enabledComponents: ['rustfs', 'keyvault'],
  effectiveRpoMinutes: 5, effectiveRtoMinutes: null, rpoStatus: 'measured', rtoStatus: 'unverified',
  targetRpoMinutes: 15, targetRtoMinutes: 120,
  lastSuccessfulSnapshotAt: '2026-11-27T09:00:00Z', lastVerifiedFullRestoreAt: null,
  snapshotAt: '2026-11-27T10:00:00Z', componentRtoMinutes: { rustfs: null, keyvault: null },
  evidenceScope: 'local', offsiteStatus: 'unverified', lastOffsiteVerifiedAt: null
};
function freshMeasuredCoverage(overrides: Partial<BackupCoverage> = {}): BackupCoverage {
  const now = Date.now();
  return {
    ...coverage, status: 'covered', effectiveRtoMinutes: 20, rpoStatus: 'measured', rtoStatus: 'measured',
    lastSuccessfulSnapshotAt: new Date(now).toISOString(), lastVerifiedFullRestoreAt: new Date(now).toISOString(),
    snapshotAt: new Date(now).toISOString(), componentRtoMinutes: { rustfs: 20, keyvault: 20 },
    evidenceScope: 'local+offsite', offsiteStatus: 'verified', lastOffsiteVerifiedAt: new Date(now).toISOString(),
    ...overrides
  };
}
const operationalStatus = {
  overall_status: 'Operational', snapshot_at: '2026-11-27T10:00:00Z', last_refreshed_at: '2026-11-27T10:00:00Z',
  generated_at: '2026-11-27T10:00:00Z', checked_at: '2026-11-27T10:00:00Z', components: [], incidents: [],
  deployment_profile: { deployment_id: 'custom-deployment', environment: 'test', build_version: 'build-1', operations_storage: 'json_files', read_at: '2026-11-27T10:00:00Z' }
};
const jobs: BackupJob[] = [
  { id: 'job-1', profileId: 'default', backupSetId: 'backup-set-1', snapshotAt: '2026-11-27T09:00:00Z', evidenceScope: 'local', targetRef: '', profileVersion: 9, component: 'rustfs', scope: 'Deployment', tenantId: null, status: 'Completed', startedAt: '2026-11-25T10:00:00Z', sha256: 'a', manifestRef: 'manifest-1' },
  { id: 'job-2', profileId: 'default', backupSetId: 'backup-set-1', snapshotAt: '2026-11-27T09:00:00Z', evidenceScope: 'local', targetRef: '', profileVersion: 9, component: 'keyvault', scope: 'Deployment', tenantId: null, status: 'Completed', startedAt: '2026-11-25T10:00:00Z', sha256: 'b', manifestRef: 'manifest-2' }
];
const pending: RestoreJob = {
  id: 'restore-1', profileId: 'default', backupIds: ['job-1', 'job-2'], profileVersion: 9,
  profileComponents: ['rustfs', 'keyvault'], backupComponents: ['rustfs', 'keyvault'], scope: 'Full', tenantId: null,
  approvalRef: 'drill-1', requester: 'operator-2', approver: null, approvedAt: null, resolution: null,
  evidenceRef: null, evidenceSha256: null, verificationMode: 'isolated-manifest', measurementStatus: 'not_measured',
  approvalAttemptId: null, approvalRequestHash: '', reportSha256: null, status: 'PendingApproval',
  requestedAt: '2026-11-25T10:05:00Z', verifiedAt: null, rpoActualMinutes: null, rtoActualMinutes: null,
  reportRef: '', error: null
};
const attempted: RestoreJob = {
  ...pending, status: 'ApprovalAttempted', approver: 'operator-1', approvedAt: '2026-11-27T10:06:00Z',
  resolution: 'Original isolated manifest verification', evidenceRef: 'evidence://original-approval',
  evidenceSha256: 'a'.repeat(64), approvalAttemptId: 'attempt-1', approvalRequestHash: 'b'.repeat(64),
  reportSha256: 'c'.repeat(64), error: 'Approval report publication requires reconciliation.'
};
const tenants: TenantAccount[] = [
  { id: 'tenant-a', name: 'Alpha', status: 'Active', employees: 2, runnerCount: 1, version: 1, updatedAt: '2026-11-26T10:00:00Z' },
  { id: 'tenant-b', name: 'Beta', status: 'Active', employees: 4, runnerCount: 2, version: 1, updatedAt: '2026-11-26T10:00:00Z' }
];

function jobPage(items: BackupJob[], nextCursor: string | null = null, truncated = false): BackupJobPage {
  return { items, next_cursor: nextCursor, snapshot_at: '2026-11-27T10:00:00Z', matched_total: items.length, truncated };
}
function restorePage(items: RestoreJob[], nextCursor: string | null = null, truncated = false): RestoreJobPage {
  return { items, next_cursor: nextCursor, snapshot_at: '2026-11-27T10:00:00Z', matched_total: items.length, truncated };
}
function tenantPage(items: TenantAccount[]) {
  return { items, next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: items.length, summary: { active: items.length, suspended: 0, totalEmployees: 0, totalRunners: 0 } };
}
function deferred<T>() {
  let resolve!: (value: T | PromiseLike<T>) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, resolve, reject };
}
function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname}{location.search}</output>;
}
function renderPage(canWrite = true, initialEntry = '/backups') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const url = new URL(initialEntry, 'http://localhost');
  if (!url.searchParams.has('workspace')) url.searchParams.set('workspace', 'all');
  const entry = `${url.pathname}${url.search}${url.hash}`;
  const view = render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[entry]}><AppThemeProvider><BackupsPage operatorId="operator-1" canWrite={canWrite} /><LocationProbe /></AppThemeProvider></MemoryRouter></QueryClientProvider>);
  return { client, ...view };
}
function useMobileViewport() {
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 390 });
}
async function chooseSelect(label: string, option: string | RegExp) {
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: label }));
  fireEvent.click(await screen.findByRole('option', { name: option }));
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.createWriteIntent.mockReturnValue({ idempotencyKey: 'backup-write-intent' });
  apiMocks.backups.mockResolvedValue([profile]);
  apiMocks.operationalStatus.mockResolvedValue(operationalStatus);
  apiMocks.backupCoverage.mockResolvedValue(coverage);
  apiMocks.backupJobs.mockResolvedValue(jobPage(jobs));
  apiMocks.restoreJobs.mockResolvedValue(restorePage([]));
  apiMocks.tenants.mockResolvedValue(tenantPage(tenants));
  apiMocks.validateBackupProfile.mockResolvedValue({ valid: true, issues: [] });
  apiMocks.saveBackupProfile.mockResolvedValue({ ...profile, version: 10 });
  apiMocks.runBackup.mockResolvedValue(jobs);
  apiMocks.requestRestore.mockResolvedValue(pending);
  apiMocks.approveRestore.mockResolvedValue({ ...pending, status: 'Verified', approver: 'operator-1' });
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
});

describe('BackupsPage profile contract', () => {
  it('shows a stale profile error with retry instead of an authoritative empty state after a cached empty refetch fails', async () => {
    apiMocks.backups.mockResolvedValue([]);
    const { client } = renderPage();
    expect(await screen.findByText('No backup profile')).toBeInTheDocument();

    apiMocks.backups.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backups('operator-1') }); });

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.getByText('Stale')).toBeInTheDocument();
    expect(screen.queryByText('No backup profile')).not.toBeInTheDocument();
    expect(screen.queryByText('Configure a backup profile before running component jobs or restore drills.')).not.toBeInTheDocument();

    apiMocks.backups.mockResolvedValue([profile]);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('textbox', { name: 'Profile version' })).toHaveValue('9');
  });

  it('resolves a valid profileId deep link and scopes every workspace query to it', async () => {
    const secondProfile = { ...profile, id: 'second', deploymentId: 'custom-deployment' };
    apiMocks.backups.mockResolvedValue([profile, secondProfile]);
    renderPage(true, '/backups?profileId=second');
    expect(await screen.findByRole('combobox', { name: 'Select backup profile' })).toHaveTextContent('second · custom-deployment');
    expect(apiMocks.backupCoverage).toHaveBeenCalledWith('second');
    expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'second', limit: 20, cursor: undefined });
    expect(apiMocks.restoreJobs).toHaveBeenCalledWith({ profile_id: 'second', limit: 20, cursor: undefined });
    expect(apiMocks.backupCoverage).not.toHaveBeenCalledWith('default');
  });

  it.each(['missing', ''])('rejects invalid profileId deep link %j without querying a workspace', async profileId => {
    renderPage(true, `/backups?profileId=${encodeURIComponent(profileId)}`);
    expect(await screen.findByText('Invalid backup profile')).toBeInTheDocument();
    expect(screen.getByText(/profileId in the URL is invalid or does not match/)).toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
    expect(apiMocks.backupJobs).not.toHaveBeenCalled();
    expect(apiMocks.restoreJobs).not.toHaveBeenCalled();
  });

  it('rejects a sole profile whose deployment does not match the authenticated deployment', async () => {
    apiMocks.operationalStatus.mockResolvedValue({ ...operationalStatus, deployment_profile: {
      ...operationalStatus.deployment_profile, deployment_id: 'authenticated-deployment'
    } });
    renderPage();
    expect(await screen.findByText('Deployment mismatch')).toBeInTheDocument();
    expect(screen.getByText(/belongs to deployment custom-deployment, but the authenticated deployment is authenticated-deployment/)).toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
    expect(apiMocks.backupJobs).not.toHaveBeenCalled();
    expect(apiMocks.restoreJobs).not.toHaveBeenCalled();
  });

  it('rejects a deep-linked mismatched profile even when other profiles exist', async () => {
    const secondProfile = { ...profile, id: 'second', deploymentId: 'other-deployment' };
    apiMocks.backups.mockResolvedValue([profile, secondProfile]);
    renderPage(true, '/backups?profileId=second');
    expect(await screen.findByText('Deployment mismatch')).toBeInTheDocument();
    expect(screen.getByText(/Backup profile second belongs to deployment other-deployment/)).toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
    expect(apiMocks.backupJobs).not.toHaveBeenCalled();
    expect(apiMocks.restoreJobs).not.toHaveBeenCalled();
  });

  it('validates and saves the full profile with version, reason and stable intent', async () => {
    renderPage();
    expect(await screen.findByRole('textbox', { name: 'Profile version' })).toHaveValue('9');
    fireEvent.change(screen.getByRole('textbox', { name: 'Retention days' }), { target: { value: '74' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Extend evidence retention' } });
    const save = screen.getByRole('button', { name: 'Save profile' });
    await waitFor(() => expect(save).toBeEnabled());
    expect(apiMocks.validateBackupProfile).toHaveBeenCalledWith(expect.objectContaining({ retentionDays: 74, targetRef: 'offsite://target', version: 9 }), expect.anything());
    apiMocks.backups.mockResolvedValue([{ ...profile, retentionDays: 74, version: 10 }]);
    fireEvent.click(save);
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledWith(
      expect.objectContaining({ ...profile, retentionDays: 74 }), 9, 'Extend evidence retention',
      { idempotencyKey: 'backup-write-intent' }
    ));
    expect(await screen.findByText('Backup profile updated.')).toBeInTheDocument();
  });

  it('serializes offsite and restore_drills tokens when draft component flags change', async () => {
    const localProfile = { ...profile, offsite: false, restoreDrills: false, components: 'postgres,postgres_pitr,rustfs,keyvault' };
    apiMocks.backups.mockResolvedValue([localProfile]);
    renderPage();
    await chooseSelect('Offsite copy', 'Enabled');
    await chooseSelect('Restore drills', 'Enabled');
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Enable offsite evidence and drills' } });
    const save = screen.getByRole('button', { name: 'Save profile' });
    await waitFor(() => expect(save).toBeEnabled());
    const expectedComponents = 'postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills';
    expect(apiMocks.validateBackupProfile).toHaveBeenCalledWith(expect.objectContaining({
      offsite: true, restoreDrills: true, components: expectedComponents
    }), expect.anything());
    fireEvent.click(save);
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledWith(
      expect.objectContaining({ offsite: true, restoreDrills: true, components: expectedComponents }),
      9, 'Enable offsite evidence and drills', { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('disables save and shows shared validation issues', async () => {
    apiMocks.validateBackupProfile.mockResolvedValue({ valid: false, issues: [{ code: 'PITR_WITHOUT_FULL', message: 'private detail', field: 'postgresPitr' }] });
    renderPage();
    await chooseSelect('Postgres full backup', 'Disabled');
    expect(await screen.findByText('PITR requires Postgres full backup to be enabled.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save profile' })).toBeDisabled();
    expect(screen.queryByText('private detail')).not.toBeInTheDocument();
  });

  it('resets dirty fields and the change reason', async () => {
    renderPage();
    await chooseSelect('Backup schedule', 'Monthly');
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Temporary' } });
    fireEvent.click(screen.getByRole('button', { name: 'Reset changes' }));
    expect(screen.getByRole('textbox', { name: 'Change reason' })).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Save profile' })).toBeDisabled();
  });

  it('confirms disable with deployment impact and a required reason', async () => {
    renderPage();
    const disable = await screen.findByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    expect(screen.getByRole('combobox', { name: 'Backup profile enabled' })).toHaveAttribute('aria-disabled', 'true');
    fireEvent.click(disable);
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Disable backup profile default \(deployment custom-deployment\)/)).toBeInTheDocument();
    expect(apiMocks.saveBackupProfile).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    expect(within(dialog).getByText('Enter a change reason.')).toBeInTheDocument();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Maintenance window' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledWith(
      { ...profile, enabled: false }, 9, 'Maintenance window', { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('rotates the toggle intent when the trimmed reason changes after a failed submission', async () => {
    apiMocks.createWriteIntent
      .mockReturnValueOnce({ idempotencyKey: 'first-toggle-intent' })
      .mockReturnValueOnce({ idempotencyKey: 'second-toggle-intent' });
    apiMocks.saveBackupProfile
      .mockRejectedValueOnce({ status: 409, code: 'IDEMPOTENCY_CONFLICT' })
      .mockResolvedValueOnce({ ...profile, enabled: false, version: 10 });
    renderPage();
    const disable = await screen.findByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    fireEvent.click(disable);
    const dialog = screen.getByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Maintenance window' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledTimes(1));
    expect(await within(dialog).findByText('The resource changed or the request conflicts with its current state. Refresh and try again.')).toBeInTheDocument();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Change reason' }), { target: { value: '  Updated maintenance window  ' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledTimes(2));
    expect(apiMocks.saveBackupProfile).toHaveBeenNthCalledWith(1,
      { ...profile, enabled: false }, 9, 'Maintenance window', { idempotencyKey: 'first-toggle-intent' });
    expect(apiMocks.saveBackupProfile).toHaveBeenNthCalledWith(2,
      { ...profile, enabled: false }, 9, 'Updated maintenance window', { idempotencyKey: 'second-toggle-intent' });
  });

  it('describes enable as manual component runs only in both locales', async () => {
    apiMocks.backups.mockResolvedValue([{ ...profile, enabled: false }]);
    renderPage();
    const enable = await screen.findByRole('button', { name: 'Enable' });
    await waitFor(() => expect(enable).toBeEnabled());
    fireEvent.click(enable);
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/The profile default \(deployment custom-deployment\) will be enabled and component jobs can be run manually\./)).toBeInTheDocument();
    expect(within(dialog).queryByText(/Scheduled jobs|restore drills will resume/i)).not.toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(dialog).getByText(/备份配置 default（部署 custom-deployment）将启用，之后可手动运行组件任务。/)).toBeInTheDocument();
  });

  it('renders toggle confirmation and draft warning as separate localized blocks in both locales', async () => {
    renderPage();
    fireEvent.change(await screen.findByRole('textbox', { name: 'Retention days' }), { target: { value: '74' } });
    const disable = screen.getByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    fireEvent.click(disable);
    const dialog = screen.getByRole('dialog');

    expect(within(dialog).getByText(/Disable backup profile default \(deployment custom-deployment\)/)).toBeInTheDocument();
    expect(within(dialog).getByText('This confirmation changes only the enabled state; other unsaved draft changes will not be submitted.')).toBeInTheDocument();

    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(dialog).getByText(/停用备份配置 default（部署 custom-deployment）/)).toBeInTheDocument();
    expect(within(dialog).getByText('本次确认只修改启用状态；其他未保存草稿不会提交。')).toBeInTheDocument();
  });

  it('confirms component job runs with a stable intent', async () => {
    renderPage();
    const run = await screen.findByRole('button', { name: 'Run component jobs' });
    await waitFor(() => expect(run).toBeEnabled());
    fireEvent.click(run);
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Run component jobs for backup profile default/)).toBeInTheDocument();
    expect(apiMocks.runBackup).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Run component jobs' }));
    await waitFor(() => expect(apiMocks.runBackup).toHaveBeenCalledWith('default', { idempotencyKey: 'backup-write-intent' }));
    expect(await screen.findByText('Backup component run finished.')).toBeInTheDocument();
  });

  it('does not report success when a returned component job is blocked', async () => {
    apiMocks.runBackup.mockResolvedValue([jobs[0], { ...jobs[1], status: 'Blocked' }]);
    renderPage();
    const run = await screen.findByRole('button', { name: 'Run component jobs' });
    await waitFor(() => expect(run).toBeEnabled());
    fireEvent.click(run);
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Run component jobs' }));
    expect(await screen.findByText('Backup component run needs attention. Incomplete components: KeyVault.')).toBeInTheDocument();
    expect(screen.queryByText('Backup component run finished.')).not.toBeInTheDocument();
  });

  it('shows a blocked offsite job and never reports the run as successful', async () => {
    const offsiteJob: BackupJob = {
      ...jobs[0], id: 'job-offsite', component: 'offsite', status: 'Blocked', evidenceScope: 'offsite',
      targetRef: 'offsite://target', manifestRef: undefined, sha256: '', error: 'No offsite backup connector is implemented.'
    };
    apiMocks.backupJobs.mockResolvedValue(jobPage([...jobs, offsiteJob]));
    apiMocks.runBackup.mockResolvedValue([...jobs, offsiteJob]);
    renderPage();
    const run = await screen.findByRole('button', { name: 'Run component jobs' });
    await waitFor(() => expect(run).toBeEnabled());
    fireEvent.click(run);
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Run component jobs' }));
    expect(await screen.findByText('Backup component run needs attention. Incomplete components: Offsite copy.')).toBeInTheDocument();
    expect(screen.queryByText('Backup component run finished.')).not.toBeInTheDocument();
    const table = await screen.findByRole('table', { name: 'Backup jobs' });
    expect(within(table).queryByText('offsite')).not.toBeInTheDocument();
    expect(within(table).getByText('Offsite copy')).toBeInTheDocument();
    expect(within(table).getByText('Blocked')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(await screen.findByText('备份组件运行需要关注。未完成的组件：异地副本。')).toBeInTheDocument();
  });

  it('submits only the loaded enabled state when a draft has unrelated edits', async () => {
    renderPage();
    fireEvent.change(await screen.findByRole('textbox', { name: 'Retention days' }), { target: { value: '74' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Unsaved draft edit' } });
    const disable = screen.getByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    fireEvent.click(disable);
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/other unsaved draft changes will not be submitted/)).toBeInTheDocument();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Maintenance window' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledWith(
      { ...profile, enabled: false }, 9, 'Maintenance window', { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('derives run confirmation components from the saved profile when coverage is unavailable', async () => {
    apiMocks.backupCoverage.mockRejectedValue(new Error('coverage unavailable'));
    renderPage();
    const run = await screen.findByRole('button', { name: 'Run component jobs' });
    await waitFor(() => expect(run).toBeEnabled());
    fireEvent.click(run);
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Components: Postgres full backup, Postgres PITR, RustFS, and KeyVault/)).toBeInTheDocument();
    expect(within(dialog).queryByText(/Components: None/)).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/Components: .*Offsite copy/)).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/Components: .*Restore drills/)).not.toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(dialog).getByText(/组件：Postgres 全量备份、Postgres PITR、RustFS和KeyVault/)).toBeInTheDocument();
  });

  it('disables save when validation refetch fails after a valid result', async () => {
    const { client } = renderPage();
    fireEvent.change(await screen.findByRole('textbox', { name: 'Retention days' }), { target: { value: '74' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Extend evidence retention' } });
    const save = screen.getByRole('button', { name: 'Save profile' });
    await waitFor(() => expect(save).toBeEnabled());
    apiMocks.validateBackupProfile.mockRejectedValueOnce({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: ['ops', 'operator-1', 'backup-profile-validation'] }); });
    await waitFor(() => expect(save).toBeDisabled());
    expect(screen.getByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
  });

  it('disables toggle when its exact candidate validation refetch fails', async () => {
    const { client } = renderPage();
    const disable = await screen.findByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    apiMocks.validateBackupProfile.mockRejectedValueOnce({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: ['ops', 'operator-1', 'backup-profile-toggle-validation'] }); });
    await waitFor(() => expect(disable).toBeDisabled());
    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
  });

  it('shows localized toggle validation issues beside the disabled toggle', async () => {
    apiMocks.backups.mockResolvedValue([{ ...profile, retentionDays: 0 }]);
    apiMocks.validateBackupProfile.mockResolvedValue({
      valid: false,
      issues: [{ code: 'INVALID_RETENTION', message: 'private detail', field: 'retentionDays' }]
    });
    renderPage();

    expect(await screen.findByText('Retention must be between 0 and 3650 days; enabled profiles require at least 1 day.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Disable' })).toBeDisabled();
    expect(screen.queryByText('private detail')).not.toBeInTheDocument();

    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('保留天数必须在 0 到 3650 天之间；启用的配置至少需要 1 天。')).toBeInTheDocument();
  });

  it('synchronizes a pristine draft when polling returns a newer profile', async () => {
    const { client } = renderPage();
    expect(await screen.findByRole('textbox', { name: 'Profile version' })).toHaveValue('9');
    apiMocks.backups.mockResolvedValue([{ ...profile, retentionDays: 80, version: 10 }]);
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backups('operator-1') }); });
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Retention days' })).toHaveValue('80'));
    expect(screen.getByRole('textbox', { name: 'Profile version' })).toHaveValue('10');
    expect(screen.queryByText('A newer backup profile version is available. Saving is paused for this draft; reload the saved profile before editing again.')).not.toBeInTheDocument();
  });

  it('closes a stale toggle confirmation and binds the next dialog to the polled profile', async () => {
    const { client } = renderPage();
    const disable = await screen.findByRole('button', { name: 'Disable' });
    await waitFor(() => expect(disable).toBeEnabled());
    fireEvent.click(disable);
    const dialog = screen.getByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Disable' }));
    expect(within(dialog).getByText('Enter a change reason.')).toBeInTheDocument();
    expect(apiMocks.validateBackupProfile).toHaveBeenCalledWith(
      expect.objectContaining({ version: 9, enabled: false }), expect.anything()
    );
    apiMocks.backups.mockResolvedValue([{ ...profile, retentionDays: 80, version: 10 }]);
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backups('operator-1') }); });
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    await waitFor(() => expect(disable).toBeEnabled());
    fireEvent.click(disable);
    const nextDialog = screen.getByRole('dialog');
    expect(within(nextDialog).getByRole('textbox', { name: 'Change reason' })).toHaveValue('');
    expect(within(nextDialog).queryByText('Enter a change reason.')).not.toBeInTheDocument();
    expect(apiMocks.validateBackupProfile).toHaveBeenCalledWith(
      expect.objectContaining({ version: 10, enabled: false }), expect.anything()
    );
    fireEvent.change(within(nextDialog).getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Maintenance window' } });
    fireEvent.click(within(nextDialog).getByRole('button', { name: 'Disable' }));
    await waitFor(() => expect(apiMocks.saveBackupProfile).toHaveBeenCalledWith(
      { ...profile, retentionDays: 80, enabled: false, version: 10 }, 10, 'Maintenance window', { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('marks a dirty draft stale and requires explicit reload when a newer profile arrives', async () => {
    const { client } = renderPage();
    fireEvent.change(await screen.findByRole('textbox', { name: 'Retention days' }), { target: { value: '74' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Change reason' }), { target: { value: 'Unsaved draft edit' } });
    apiMocks.backups.mockResolvedValue([{ ...profile, retentionDays: 80, version: 10 }]);
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backups('operator-1') }); });
    expect(await screen.findByText('A newer backup profile version is available. Saving is paused for this draft; reload the saved profile before editing again.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save profile' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Disable' })).toBeDisabled();
    expect(screen.getByRole('textbox', { name: 'Retention days' })).toHaveValue('74');
    fireEvent.click(screen.getByRole('button', { name: 'Reload saved profile' }));
    expect(screen.getByRole('textbox', { name: 'Retention days' })).toHaveValue('80');
    expect(screen.getByRole('textbox', { name: 'Profile version' })).toHaveValue('10');
    expect(screen.getByRole('textbox', { name: 'Change reason' })).toHaveValue('');
  });
});

describe('BackupsPage restore contract', () => {
  it('requires every current profile component for Full scope and localizes missing components', async () => {
    apiMocks.backupCoverage.mockResolvedValue({ ...coverage, enabledComponents: ['postgres', 'rustfs'] });
    apiMocks.backupJobs.mockResolvedValue(jobPage([jobs[0]]));
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeDisabled();
    expect(screen.getByText('Full scope also requires: Postgres full backup.')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('完整范围还需要：Postgres 全量备份。')).toBeInTheDocument();
  });

  it('labels restore options with localized components and the shared SnapshotAt instead of StartedAt', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage([
      { ...jobs[0], component: 'postgres', startedAt: '2025-01-01T00:00:00Z' },
      { ...jobs[1], component: 'rustfs', startedAt: '2025-01-01T00:00:00Z' }
    ]));
    renderPage();
    fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'Completed backup set' }));
    const option = await screen.findByRole('option', { name: /backup-set-1/ });
    expect(option).toHaveTextContent('Postgres full backup and RustFS');
    expect(option).toHaveTextContent('SnapshotAt:');
    expect(option).toHaveTextContent('2026');
    expect(option).not.toHaveTextContent('2025');
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('option', { name: /backup-set-1/ })).toHaveTextContent('Postgres 全量备份和RustFS');
  });

  it('aggregates a completed backup set across a bounded page boundary before requesting restore', async () => {
    const filler = Array.from({ length: 99 }, (_, index) => ({
      ...jobs[0], id: `filler-${index}`, backupSetId: `filler-set-${index}`, status: 'Running'
    }));
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number; cursor?: string }) => {
      if (query.limit === 100) {
        return query.cursor
          ? jobPage([jobs[1]])
          : jobPage([...filler, jobs[0]], 'backup-set-next', true);
      }
      return jobPage(jobs);
    });
    renderPage();
    await chooseSelect('Completed backup set', /backup-set-1/);
    const request = screen.getByRole('button', { name: 'Request restore approval' });
    await waitFor(() => expect(request).toBeEnabled());
    fireEvent.click(request);
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledWith(
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'backup-write-intent' }
    ));
    expect(apiMocks.backupJobs).toHaveBeenCalledWith(
      { profile_id: 'default', limit: 100, cursor: 'backup-set-next' }, expect.anything()
    );
  });

  it('fails closed when candidate pages do not share one snapshot_at', async () => {
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number; cursor?: string }) => {
      if (query.limit === 100) {
        return query.cursor
          ? { ...jobPage([jobs[1]]), snapshot_at: '2026-11-27T10:00:01Z' }
          : jobPage([jobs[0]], 'backup-set-next', true);
      }
      return jobPage(jobs);
    });
    renderPage();
    expect(await screen.findByText('Complete backup-set candidates could not be loaded from one consistent snapshot. Refresh and try again.')).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Completed backup set' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request restore approval' })).not.toBeInTheDocument();
  });

  it('fails closed when a backup set split across pages is missing its shared SnapshotAt', async () => {
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number; cursor?: string }) => {
      if (query.limit === 100) {
        return query.cursor
          ? jobPage([{ ...jobs[1], snapshotAt: null }])
          : jobPage([jobs[0]], 'backup-set-next', true);
      }
      return jobPage(jobs);
    });
    renderPage();
    expect(await screen.findByText('No completed backup sets')).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Completed backup set' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request restore approval' })).not.toBeInTheDocument();
  });

  it('bounds candidate pagination and fails closed when the snapshot cannot be completed', async () => {
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number }) =>
      query.limit === 100 ? jobPage([], 'backup-set-next', true) : jobPage(jobs));
    renderPage();
    expect(await screen.findByText('Complete backup-set candidates could not be loaded from one consistent snapshot. Refresh and try again.')).toBeInTheDocument();
    expect(apiMocks.backupJobs.mock.calls.filter(([query]) => query.limit === 100)).toHaveLength(20);
  });

  it('fails closed when any selected backup belongs to an older profile version', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage(jobs.map((job, index) => index === 1 ? { ...job, profileVersion: 8 } : job)));
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    expect(screen.getByText('The selected backups belong to an older profile version. Refresh backup jobs and select a complete set from the current version.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeDisabled();
  });

  it('rejects tenant-scoped evidence for Full scope', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage(jobs.map(job => ({ ...job, scope: 'Tenant', tenantId: 'tenant-a' }))));
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    expect(screen.getByText('Full restore only accepts deployment-scoped evidence with no tenant. This backup set contains unsupported evidence.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeDisabled();
  });

  it('requires an explicit tenant and matching tenant-scoped backups', async () => {
    const tenantJobs = jobs.map(job => ({ ...job, scope: 'Tenant', tenantId: 'tenant-a' }));
    apiMocks.backupJobs.mockResolvedValue(jobPage(tenantJobs));
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    await chooseSelect('Restore scope', 'Tenant');
    expect(screen.getByText('Tenant restore requires an explicit tenant selection.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeDisabled();
    fireEvent.change(screen.getByRole('combobox', { name: 'Restore tenant' }), { target: { value: 'Alpha' } });
    fireEvent.click(await screen.findByRole('option', { name: 'Alpha' }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Request restore approval' }));
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledWith(
      ['job-1', 'job-2'], 'Tenant', 'tenant-a', { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('shows unsupported scope guidance when tenant evidence does not match', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage(jobs.map(job => ({ ...job, scope: 'Tenant', tenantId: 'tenant-b' }))));
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    await chooseSelect('Restore scope', 'Tenant');
    fireEvent.change(screen.getByRole('combobox', { name: 'Restore tenant' }), { target: { value: 'Alpha' } });
    fireEvent.click(await screen.findByRole('option', { name: 'Alpha' }));
    expect(await screen.findByText('This backup set cannot prove recovery for the selected tenant. Every backup must have Scope=Tenant and a matching TenantId.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request restore approval' })).toBeDisabled();
  });

  it('omits tenantId for Full restore requests', async () => {
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    fireEvent.click(screen.getByRole('button', { name: 'Request restore approval' }));
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledWith(
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it('rotates the request intent after success for a repeated deliberate action', async () => {
    apiMocks.createWriteIntent
      .mockReturnValueOnce({ idempotencyKey: 'first-restore-intent' })
      .mockReturnValueOnce({ idempotencyKey: 'second-restore-intent' });
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    const request = screen.getByRole('button', { name: 'Request restore approval' });
    await waitFor(() => expect(request).toBeEnabled());
    fireEvent.click(request);
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('Restore requested. Pending approval by a different operator.')).toBeInTheDocument();
    await waitFor(() => expect(request).toBeEnabled());
    fireEvent.click(request);
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledTimes(2));
    expect(apiMocks.requestRestore).toHaveBeenNthCalledWith(1,
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'first-restore-intent' });
    expect(apiMocks.requestRestore).toHaveBeenNthCalledWith(2,
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'second-restore-intent' });
  });

  it('retains the request intent across an error and retry', async () => {
    apiMocks.requestRestore.mockRejectedValueOnce({ status: 503, code: 'SERVICE_UNAVAILABLE' })
      .mockResolvedValueOnce(pending);
    renderPage();
    await chooseSelect('Completed backup set', /backup-s/);
    const request = screen.getByRole('button', { name: 'Request restore approval' });
    await waitFor(() => expect(request).toBeEnabled());
    fireEvent.click(request);
    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    fireEvent.click(request);
    await waitFor(() => expect(apiMocks.requestRestore).toHaveBeenCalledTimes(2));
    expect(apiMocks.requestRestore).toHaveBeenNthCalledWith(1,
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'backup-write-intent' });
    expect(apiMocks.requestRestore).toHaveBeenNthCalledWith(2,
      ['job-1', 'job-2'], 'Full', undefined, { idempotencyKey: 'backup-write-intent' });
  });

  it('disables self-approval with a localized explanation', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...pending, requester: 'operator-1' }]));
    renderPage();
    const approve = await screen.findByRole('button', { name: 'Approve manifest verification' });
    expect(approve).toBeDisabled();
    expect(screen.getByText('The requester cannot approve their own restore request. Another operator must approve it.')).toBeInTheDocument();
    fireEvent.click(approve);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows approval evidence, stays open on error and reuses the write intent', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    apiMocks.approveRestore.mockRejectedValueOnce({ status: 409, code: 'CHECKSUM_MISMATCH' })
      .mockResolvedValueOnce({ ...pending, status: 'Verified', approver: 'operator-1' });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(within(dialog).getByText('operator-2')).toBeInTheDocument();
    expect(within(dialog).getByText('drill-1')).toBeInTheDocument();
    expect(within(dialog).queryByText('custom-deployment')).not.toBeInTheDocument();
    expect(within(dialog).queryByText('Tenant')).not.toBeInTheDocument();
    expect(await within(dialog).findByText('backup-set-1')).toBeInTheDocument();
    expect(within(dialog).getByRole('textbox', { name: 'Verification mode' })).toHaveValue('Manifest integrity verification (isolated-manifest)');
    expect(within(dialog).getByText('Measurement status')).toBeInTheDocument();
    expect(within(dialog).getByText('Not measured')).toBeInTheDocument();
    expect(within(dialog).getByText(/isolated-manifest verifies manifest hashes and references only/)).toBeInTheDocument();
    const confirm = within(dialog).getByRole('button', { name: 'Approve manifest verification' });
    expect(confirm).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Resolution' }), { target: { value: 'Manifest verified in isolation' } });
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Evidence reference' }), { target: { value: 'evidence://restore-1' } });
    fireEvent.click(confirm);
    expect(await within(dialog).findByText('The resource changed or the request conflicts with its current state. Refresh and try again.')).toBeInTheDocument();
    expect(screen.getByTestId('restore-approval-dialog')).toBeInTheDocument();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Resolution' }), { target: { value: '  Manifest verified in isolation  ' } });
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Evidence reference' }), { target: { value: '  evidence://restore-1  ' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(apiMocks.approveRestore).toHaveBeenCalledTimes(2));
    expect(apiMocks.approveRestore).toHaveBeenNthCalledWith(1, 'restore-1', 'Manifest verified in isolation', 'evidence://restore-1', 'isolated-manifest', { idempotencyKey: 'backup-write-intent' });
    expect(apiMocks.approveRestore).toHaveBeenNthCalledWith(2, 'restore-1', 'Manifest verified in isolation', 'evidence://restore-1', 'isolated-manifest', { idempotencyKey: 'backup-write-intent' });
    await waitFor(() => expect(screen.queryByTestId('restore-approval-dialog')).not.toBeInTheDocument());
    expect(await screen.findByText('Manifest integrity verified by a second operator.')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('manifest 完整性已由另一位 Operator 验证。')).toBeInTheDocument();
  });

  it('rotates the approval intent when the editable payload changes after a failed submission', async () => {
    apiMocks.createWriteIntent
      .mockReturnValueOnce({ idempotencyKey: 'first-approval-intent' })
      .mockReturnValueOnce({ idempotencyKey: 'second-approval-intent' });
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    apiMocks.approveRestore.mockRejectedValueOnce({ status: 409, code: 'CHECKSUM_MISMATCH' })
      .mockResolvedValueOnce({ ...pending, status: 'Verified', approver: 'operator-1' });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    const resolution = within(dialog).getByRole('textbox', { name: 'Resolution' });
    const evidenceRef = within(dialog).getByRole('textbox', { name: 'Evidence reference' });
    const confirm = within(dialog).getByRole('button', { name: 'Approve manifest verification' });
    await within(dialog).findByText('backup-set-1');

    fireEvent.change(resolution, { target: { value: 'Manifest verified in isolation' } });
    fireEvent.change(evidenceRef, { target: { value: 'evidence://restore-1' } });
    await waitFor(() => expect(confirm).toBeEnabled());
    fireEvent.click(confirm);
    expect(await within(dialog).findByText('The resource changed or the request conflicts with its current state. Refresh and try again.')).toBeInTheDocument();

    fireEvent.change(resolution, { target: { value: 'Manifest verified after evidence review' } });
    fireEvent.change(evidenceRef, { target: { value: 'evidence://restore-1-reviewed' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(apiMocks.approveRestore).toHaveBeenCalledTimes(2));
    expect(apiMocks.approveRestore).toHaveBeenNthCalledWith(1,
      'restore-1', 'Manifest verified in isolation', 'evidence://restore-1', 'isolated-manifest',
      { idempotencyKey: 'first-approval-intent' });
    expect(apiMocks.approveRestore).toHaveBeenNthCalledWith(2,
      'restore-1', 'Manifest verified after evidence review', 'evidence://restore-1-reviewed', 'isolated-manifest',
      { idempotencyKey: 'second-approval-intent' });
  });

  it('localizes request-bound component identifiers in approval details', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(within(dialog).getAllByText('RustFS and KeyVault')).toHaveLength(2);
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(dialog).getAllByText('RustFS和KeyVault')).toHaveLength(2);
  });

  it('reconciles an approval attempt with the original approver and locked request-bound content', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([attempted]));
    renderPage();
    const reconcile = await screen.findByRole('button', { name: 'Reconcile manifest verification' });
    expect(reconcile).toBeEnabled();
    expect(screen.getByText(/The approval report publication result requires reconciliation/)).toBeInTheDocument();
    fireEvent.click(reconcile);
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(within(dialog).getByRole('heading', { name: 'Reconcile manifest verification' })).toBeInTheDocument();
    expect(within(dialog).getByRole('textbox', { name: 'Resolution' })).toHaveValue('Original isolated manifest verification');
    expect(within(dialog).getByRole('textbox', { name: 'Resolution' })).toBeDisabled();
    expect(within(dialog).getByRole('textbox', { name: 'Evidence reference' })).toHaveValue('evidence://original-approval');
    expect(within(dialog).getByRole('textbox', { name: 'Evidence reference' })).toBeDisabled();
    expect(within(dialog).getByRole('textbox', { name: 'Verification mode' })).toHaveValue('Manifest integrity verification (isolated-manifest)');
    expect(within(dialog).getByRole('textbox', { name: 'Verification mode' })).toBeDisabled();
    expect(await within(dialog).findByText('backup-set-1')).toBeInTheDocument();
    const confirm = within(dialog).getByRole('button', { name: 'Reconcile manifest verification' });
    await waitFor(() => expect(confirm).toBeEnabled());
    fireEvent.click(confirm);
    await waitFor(() => expect(apiMocks.approveRestore).toHaveBeenCalledWith(
      'restore-1', 'Original isolated manifest verification', 'evidence://original-approval', 'isolated-manifest',
      { idempotencyKey: 'backup-write-intent' }
    ));
  });

  it.each([
    ['approvalAttemptId', null],
    ['approvalRequestHash', '   '],
    ['reportSha256', null],
    ['approvedAt', null],
    ['evidenceSha256', '   '],
    ['resolution', '   '],
    ['evidenceRef', null],
    ['verificationMode', null]
  ] as const)('blocks reconciliation when %s is missing', async (field, value) => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...attempted, [field]: value }]));
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Reconcile manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(await within(dialog).findByText('The original approval attempt is missing required audit data or verification content; this approval attempt cannot be resubmitted.')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Reconcile manifest verification' })).toBeDisabled();
    expect(apiMocks.approveRestore).not.toHaveBeenCalled();
  });

  it('localizes the incomplete reconciliation state', async () => {
    await i18n.changeLanguage('zh-CN');
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...attempted, reportSha256: null }]));
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: '核对 manifest 验证' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(await within(dialog).findByText('原始审批尝试缺少必需的审计数据或验证内容；无法重新提交此次审批尝试。')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: '核对 manifest 验证' })).toBeDisabled();
  });

  it('keeps reconciliation available as a full-width mobile action without weakening approver checks', async () => {
    useMobileViewport();
    apiMocks.restoreJobs.mockResolvedValue(restorePage([attempted]));
    renderPage();
    const reconcile = await screen.findByRole('button', { name: 'Reconcile manifest verification' });
    expect(reconcile).toHaveStyle({ minHeight: '44px', width: '100%' });
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    fireEvent.click(reconcile);
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(within(dialog).getByRole('textbox', { name: 'Resolution' })).toBeDisabled();
    expect(within(dialog).getByRole('textbox', { name: 'Evidence reference' })).toBeDisabled();
  });

  it('blocks reconciliation by another operator or the requester', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...attempted, approver: 'operator-3' }]));
    const { unmount } = renderPage();
    const wrongApprover = await screen.findByRole('button', { name: 'Reconcile manifest verification' });
    expect(wrongApprover).toBeDisabled();
    expect(screen.getByText('Only the original approver can reconcile this approval attempt.')).toBeInTheDocument();
    unmount();
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...attempted, requester: 'operator-1', approver: 'operator-2' }]));
    renderPage();
    const selfApproval = await screen.findByRole('button', { name: 'Reconcile manifest verification' });
    expect(selfApproval).toBeDisabled();
    expect(screen.getByText('The requester cannot approve their own restore request. Another operator must approve it.')).toBeInTheDocument();
  });

  it('shows Not provided and blocks approval when request-bound snapshots are missing', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{
      ...pending, profileVersion: null, profileComponents: [], backupComponents: []
    }]));
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(await within(dialog).findByText('The request-bound evidence snapshot is incomplete or inconsistent. Refresh backup jobs and restore records before approving.')).toBeInTheDocument();
    expect(within(dialog).getAllByText('Not provided').length).toBeGreaterThanOrEqual(3);
    expect(within(dialog).getByRole('button', { name: 'Approve manifest verification' })).toBeDisabled();
    expect(within(dialog).getByRole('textbox', { name: 'Resolution' })).toBeDisabled();
  });

  it('does not fabricate backup-set evidence when exact jobs cannot be loaded', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage([]));
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Approve manifest verification' }));
    const dialog = screen.getByTestId('restore-approval-dialog');
    expect(await within(dialog).findByText('The request-bound evidence snapshot is incomplete or inconsistent. Refresh backup jobs and restore records before approving.')).toBeInTheDocument();
    expect(within(dialog).getAllByText('Not provided').length).toBeGreaterThanOrEqual(2);
    expect(within(dialog).queryByText(/job-1/)).not.toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Approve manifest verification' })).toBeDisabled();
  });
});

describe('BackupsPage paging, evidence and presentation', () => {
  it('opens the profile workspace by default and switches to jobs', async () => {
    renderPage(true, '/backups?workspace=profile');
    expect(await screen.findByRole('textbox', { name: 'Profile version' })).toHaveValue('9');
    expect(screen.queryByRole('heading', { name: 'Backup jobs' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Backup jobs' }));
    expect(await screen.findByRole('heading', { name: 'Backup jobs' })).toBeInTheDocument();
    expect(screen.queryByRole('textbox', { name: 'Profile version' })).not.toBeInTheDocument();
  });

  it('scopes paged job queries to the selected profile and supports next/previous', async () => {
    const secondProfile = { ...profile, id: 'second', deploymentId: 'custom-deployment' };
    apiMocks.backups.mockResolvedValue([profile, secondProfile]);
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; cursor?: string }) => jobPage(
      query.profile_id === 'second' ? [{ ...jobs[0], id: 'second-job', profileId: 'second', backupSetId: 'second-set' }] : jobs,
      query.cursor ? null : 'next-cursor', !query.cursor
    ));
    renderPage();
    expect(await screen.findByRole('heading', { name: 'Selection required' })).toBeInTheDocument();
    expect(apiMocks.backupCoverage).not.toHaveBeenCalled();
    expect(apiMocks.backupJobs).not.toHaveBeenCalled();
    expect(apiMocks.restoreJobs).not.toHaveBeenCalled();
    await chooseSelect('Select backup profile', /default/);
    await screen.findByText('RustFS');
    expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: undefined });
    expect(screen.getByTestId('location')).toHaveTextContent(/\/backups\?.*profileId=default/);
    await chooseSelect('Select backup profile', /second/);
    await waitFor(() => expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'second', limit: 20, cursor: undefined }));
    expect(await screen.findByText('second-set')).toBeInTheDocument();
    expect(screen.getByTestId('location')).toHaveTextContent(/\/backups\?.*profileId=second/);
    await chooseSelect('Select backup profile', /default/);
    const panel = await screen.findByTestId('backup-jobs-panel');
    fireEvent.click(within(panel).getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: 'next-cursor' }));
    fireEvent.click(within(panel).getByRole('button', { name: 'Previous' }));
    await waitFor(() => expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: undefined }));
  });

  it('shows the expired notice only after first-page recovery succeeds', async () => {
    const firstPageRecovery = deferred<BackupJobPage>();
    let firstPageRequests = 0;
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number; cursor?: string }) => {
      if (query.limit === 100) return jobPage(jobs);
      if (query.cursor === 'expired-cursor') throw { status: 400, code: 'INVALID_CURSOR' };
      if (!query.cursor) {
        firstPageRequests += 1;
        if (firstPageRequests >= 2) return firstPageRecovery.promise;
        return jobPage(jobs, 'expired-cursor', true);
      }
      return jobPage(jobs);
    });
    renderPage();
    const panel = await screen.findByTestId('backup-jobs-panel');
    const next = await within(panel).findByRole('button', { name: 'Next' });
    await waitFor(() => expect(next).toBeEnabled());
    fireEvent.click(next);
    await waitFor(() => expect(firstPageRequests).toBeGreaterThanOrEqual(2));
    expect(screen.queryByText('The pagination snapshot expired and the first page was restored. Select the next page again if needed.')).not.toBeInTheDocument();
    await act(async () => { firstPageRecovery.resolve(jobPage(jobs, 'fresh-cursor', true)); });
    expect(await screen.findByText('The pagination snapshot expired and the first page was restored. Select the next page again if needed.')).toBeInTheDocument();
    await waitFor(() => expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: undefined }));
    expect(within(panel).getByRole('button', { name: 'Previous' })).toBeInTheDocument();
    const recoveredNext = within(panel).getByRole('button', { name: 'Next' });
    await waitFor(() => expect(recoveredNext).toBeEnabled());
    fireEvent.click(recoveredNext);
    await waitFor(() => expect(apiMocks.backupJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: 'fresh-cursor' }));
    expect(screen.queryByText('The pagination snapshot expired and the first page was restored. Select the next page again if needed.')).not.toBeInTheDocument();
  });

  it('shows the real first-page recovery error and keeps paging controls without an expired notice', async () => {
    const firstPageRecovery = deferred<BackupJobPage>();
    let firstPageRequests = 0;
    apiMocks.backupJobs.mockImplementation(async (query: { profile_id: string; limit?: number; cursor?: string }) => {
      if (query.limit === 100) return jobPage(jobs);
      if (query.cursor === 'expired-cursor') throw { status: 400, code: 'INVALID_CURSOR' };
      if (!query.cursor) {
        firstPageRequests += 1;
        if (firstPageRequests >= 2) return firstPageRecovery.promise;
        return jobPage(jobs, 'expired-cursor', true);
      }
      return jobPage(jobs);
    });
    renderPage();
    const panel = await screen.findByTestId('backup-jobs-panel');
    const next = await within(panel).findByRole('button', { name: 'Next' });
    await waitFor(() => expect(next).toBeEnabled());
    fireEvent.click(next);
    await waitFor(() => expect(firstPageRequests).toBeGreaterThanOrEqual(2));
    await act(async () => { firstPageRecovery.reject({ status: 503, code: 'SERVICE_UNAVAILABLE' }); });
    expect((await screen.findAllByText('The service is temporarily unavailable. Please try again later.')).length).toBeGreaterThan(0);
    expect(screen.queryByText('The pagination snapshot expired and the first page was restored. Select the next page again if needed.')).not.toBeInTheDocument();
    expect(within(panel).getByRole('button', { name: 'Previous' })).toBeInTheDocument();
    await waitFor(() => expect(within(panel).getByRole('button', { name: 'Next' })).toBeEnabled());
  });

  it('resets restore pagination and keeps controls reachable on INVALID_CURSOR', async () => {
    apiMocks.restoreJobs.mockImplementation(async (query: { profile_id: string; cursor?: string }) => {
      if (query.cursor === 'expired-cursor') throw { status: 400, code: 'INVALID_CURSOR' };
      return restorePage([pending], query.cursor ? null : 'expired-cursor', !query.cursor);
    });
    renderPage();
    const panel = await screen.findByTestId('restore-jobs-panel');
    const next = await within(panel).findByRole('button', { name: 'Next' });
    await waitFor(() => expect(next).toBeEnabled());
    fireEvent.click(next);
    expect(await screen.findByText('The pagination snapshot expired and the first page was restored. Select the next page again if needed.')).toBeInTheDocument();
    await waitFor(() => expect(apiMocks.restoreJobs).toHaveBeenCalledWith({ profile_id: 'default', limit: 20, cursor: undefined }));
    expect(within(panel).getByRole('button', { name: 'Previous' })).toBeInTheDocument();
    await waitFor(() => expect(within(panel).getByRole('button', { name: 'Next' })).toBeEnabled());
  });

  it.each([false, true])('localizes backup job component identifiers with mobile=%s', async mobile => {
    if (mobile) useMobileViewport();
    apiMocks.backupJobs.mockResolvedValue(jobPage([{ ...jobs[0], component: 'postgres' }]));
    renderPage(false);
    const panel = await screen.findByTestId('backup-jobs-panel');

    expect(await within(panel).findByText('Postgres full backup')).toBeInTheDocument();
    expect(within(panel).queryByText('postgres')).not.toBeInTheDocument();

    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(await within(panel).findByText('Postgres 全量备份')).toBeInTheDocument();
    expect(within(panel).queryByText('postgres')).not.toBeInTheDocument();
  });

  it('keeps cached rows visible with a stale banner after a background error', async () => {
    const { client } = renderPage();
    const table = await screen.findByRole('table', { name: 'Backup jobs' });
    expect(within(table).getByText('RustFS')).toBeInTheDocument();
    apiMocks.backupJobs.mockRejectedValue(new Error('private backend detail'));
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backupJobs('operator-1', 'default') }); });
    expect((await screen.findAllByText('Stale')).length).toBeGreaterThan(0);
    expect(within(screen.getByRole('table', { name: 'Backup jobs' })).getByText('RustFS')).toBeInTheDocument();
    expect(screen.queryByText(/private backend detail/)).not.toBeInTheDocument();
  });

  it('shows only the stale error for backup jobs after a cached-empty background failure', async () => {
    apiMocks.backupJobs.mockResolvedValue(jobPage([]));
    const { client } = renderPage(false);
    expect(await screen.findByText('No backup jobs')).toBeInTheDocument();

    apiMocks.backupJobs.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backupJobs('operator-1', 'default') }); });

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.queryByText('No backup jobs')).not.toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Backup jobs' })).not.toBeInTheDocument();
  });

  it('keeps cached restore rows visible with a stale banner after a background error', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    const { client } = renderPage(false);
    const table = await screen.findByRole('table', { name: 'Restore approvals and manifest verification' });
    expect(within(table).getByText('operator-2')).toBeInTheDocument();

    apiMocks.restoreJobs.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.restoreJobs('operator-1', 'default') }); });

    expect((await screen.findAllByText('Stale')).length).toBeGreaterThan(0);
    expect(within(screen.getByRole('table', { name: 'Restore approvals and manifest verification' })).getByText('operator-2')).toBeInTheDocument();
    expect(screen.getByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
  });

  it('shows only the stale error for restore jobs after a cached-empty background failure', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([]));
    const { client } = renderPage(false);
    expect(await screen.findByText('No restore verification requests')).toBeInTheDocument();

    apiMocks.restoreJobs.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.restoreJobs('operator-1', 'default') }); });

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.queryByText('No restore verification requests')).not.toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Restore approvals and manifest verification' })).not.toBeInTheDocument();
  });

  it('replaces content on initial job and restore errors without empty states', async () => {
    apiMocks.backupJobs.mockRejectedValue(new Error('Backup jobs unavailable: private detail'));
    apiMocks.restoreJobs.mockRejectedValue(new Error('Restore drills unavailable: private detail'));
    renderPage();
    const safeMessage = i18n.t('common.errors.unexpected');
    expect((await screen.findAllByText(safeMessage)).length).toBeGreaterThan(0);
    expect(screen.queryByText('No backup jobs')).not.toBeInTheDocument();
    expect(screen.queryByText('No restore verification requests')).not.toBeInTheDocument();
    expect(screen.queryByText(/private detail/)).not.toBeInTheDocument();
  });

  it('shows localized loading for pending approvals and validates zero only after the first restore page arrives', async () => {
    await i18n.changeLanguage('zh-CN');
    const pendingRestores = deferred<RestoreJobPage>();
    apiMocks.restoreJobs.mockReturnValue(pendingRestores.promise);
    renderPage(false);
    await screen.findByTestId('coverage-overall-status');

    const value = screen.getByTestId('pending-approvals-value');
    expect(value).toHaveTextContent('正在加载…');
    expect(value).toHaveAttribute('data-tone', 'default');

    await act(async () => pendingRestores.resolve(restorePage([])));
    await waitFor(() => expect(screen.getByTestId('pending-approvals-value')).toHaveTextContent('0'));
    expect(screen.getByTestId('pending-approvals-value')).toHaveAttribute('data-tone', 'success');
  });

  it('shows unknown for pending approvals on an initial restore error', async () => {
    apiMocks.restoreJobs.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    renderPage(false);

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    const value = screen.getByTestId('pending-approvals-value');
    expect(value).toHaveTextContent('Unknown');
    expect(value).toHaveAttribute('data-tone', 'default');
  });

  it('keeps a validated positive pending count warning-tone visible when coverage initially fails', async () => {
    apiMocks.backupCoverage.mockRejectedValue(new Error('coverage unavailable'));
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    renderPage(false);

    expect(await screen.findByText(i18n.t('common.errors.unexpected'))).toBeInTheDocument();
    const value = screen.getByTestId('pending-approvals-value');
    expect(value).toHaveTextContent('1');
    expect(value).toHaveAttribute('data-tone', 'warning');
  });

  it('marks pending approvals stale instead of zero after a cached-empty background failure', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([]));
    const { client } = renderPage(false);
    await screen.findByTestId('coverage-overall-status');
    await waitFor(() => expect(screen.getByTestId('pending-approvals-value')).toHaveTextContent('0'));
    expect(screen.getByTestId('pending-approvals-value')).toHaveAttribute('data-tone', 'success');

    apiMocks.restoreJobs.mockRejectedValue({ status: 503, code: 'SERVICE_UNAVAILABLE' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.restoreJobs('operator-1', 'default') }); });

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.getByTestId('pending-approvals-value')).toHaveTextContent('Stale');
    expect(screen.getByTestId('pending-approvals-value')).toHaveAttribute('data-tone', 'default');
    expect(screen.queryByText('No restore verification requests')).not.toBeInTheDocument();
  });

  it('localizes coverage component lists and component RTO evidence keys in both locales', async () => {
    apiMocks.backupCoverage.mockResolvedValue({
      ...coverage, enabledComponents: ['postgres', 'rustfs'], componentRtoMinutes: { postgres: null, rustfs: 20 }
    });
    renderPage(false);
    expect(await screen.findByText('Components: Postgres full backup and RustFS')).toBeInTheDocument();
    expect(screen.getByText('2 components')).toBeInTheDocument();
    expect(screen.getByText('Component RTO evidence: Postgres full backup: Not measured and RustFS: 20 min')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByText('组件：Postgres 全量备份和RustFS')).toBeInTheDocument();
    expect(screen.getByText('2 个组件')).toBeInTheDocument();
    expect(screen.getByText('组件 RTO 证据：Postgres 全量备份：未测量和RustFS：20分钟')).toBeInTheDocument();
  });

  it.each([
    ['missed', 'error'], ['unverified', 'warning'], ['measured', 'success'], ['not_configured', 'neutral']
  ])('renders %s RPO/RTO with %s tone', async (status, tone) => {
    apiMocks.backupCoverage.mockResolvedValue({
      ...coverage, snapshotAt: new Date().toISOString(), rpoStatus: status, rtoStatus: status,
      effectiveRtoMinutes: status === 'measured' ? 20 : null
    });
    renderPage(false);
    expect(await screen.findByTestId('coverage-rpo-status')).toHaveAttribute('data-tone', tone);
    expect(screen.getByTestId('coverage-rto-status')).toHaveAttribute('data-tone', tone);
  });

  it('downgrades every coverage sub-status tone when the snapshot is stale', async () => {
    apiMocks.backupCoverage.mockResolvedValue(freshMeasuredCoverage({
      snapshotAt: new Date(Date.now() - 3 * 60_000).toISOString()
    }));
    renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    for (const testId of ['coverage-rpo-status', 'coverage-rto-status', 'coverage-offsite-status', 'coverage-measurement-status', 'coverage-freshness-status']) {
      expect(screen.getByTestId(testId)).toHaveAttribute('data-tone', 'warning');
    }
    expect(screen.getByTestId('coverage-freshness-status')).toHaveTextContent('Stale');
  });

  it('downgrades every coverage sub-status tone after a background coverage failure', async () => {
    apiMocks.backupCoverage.mockResolvedValue(freshMeasuredCoverage());
    const { client } = renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'success');
    apiMocks.backupCoverage.mockRejectedValue(new Error('coverage unavailable'));
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backupCoverage('operator-1', 'default') }); });
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    for (const testId of ['coverage-rpo-status', 'coverage-rto-status', 'coverage-offsite-status', 'coverage-measurement-status', 'coverage-freshness-status']) {
      expect(screen.getByTestId(testId)).toHaveAttribute('data-tone', 'warning');
    }
    expect(screen.getByTestId('coverage-freshness-status')).toHaveTextContent('Stale');
  });

  it('keeps offsite uncertainty warning when local RPO is missed', async () => {
    apiMocks.backupCoverage.mockResolvedValue(freshMeasuredCoverage({
      status: 'missed', rpoStatus: 'missed', effectiveRpoMinutes: 16,
      offsiteStatus: 'unverified', evidenceScope: 'local', lastOffsiteVerifiedAt: null
    }));
    renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-overall-status')).toHaveTextContent('Unverified');
    expect(screen.getByTestId('coverage-rpo-status')).toHaveAttribute('data-tone', 'error');
    expect(screen.getByTestId('coverage-offsite-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-freshness-status')).toHaveAttribute('data-tone', 'success');
  });

  it('never presents missing restore evidence as healthy', async () => {
    apiMocks.backupCoverage.mockResolvedValue({ ...coverage, lastSuccessfulSnapshotAt: null, lastVerifiedFullRestoreAt: null });
    renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-overall-status')).toHaveTextContent('Unverified');
    expect(screen.getByText('Shared recovery point (SnapshotAt): Never')).toBeInTheDocument();
    expect(screen.getByText('Last measured Full restore: Never')).toBeInTheDocument();
  });

  it('does not show a measured tone when the effective value is missing', async () => {
    apiMocks.backupCoverage.mockResolvedValue({ ...coverage, effectiveRpoMinutes: null });
    renderPage(false);
    expect(await screen.findByTestId('coverage-rpo-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
  });

  it('retains measured coverage values on background errors', async () => {
    const { client } = renderPage(false);
    expect(await screen.findByText('Effective RPO: 5 min')).toBeInTheDocument();
    apiMocks.backupCoverage.mockRejectedValue(new Error('coverage unavailable'));
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backupCoverage('operator-1', 'default') }); });
    expect(screen.getByText('Effective RPO: 5 min')).toBeInTheDocument();
    expect(await screen.findByText('Stale')).toBeInTheDocument();
  });

  it('computes snapshot age from snapshotAt rather than the query update time', async () => {
    apiMocks.backupCoverage.mockResolvedValue({ ...coverage, snapshotAt: new Date(Date.now() - 10 * 60_000).toISOString() });
    renderPage(false);
    expect(await screen.findByText(/Coverage snapshot: .* \(10 min old\)/)).toBeInTheDocument();
    expect(screen.getByTestId('coverage-freshness-status')).toHaveTextContent('Stale');
  });

  it('suppresses green for an old coverage snapshot even when RPO and RTO are measured', async () => {
    const now = Date.now();
    apiMocks.backups.mockResolvedValue([{ ...profile, offsite: false }]);
    apiMocks.backupCoverage.mockResolvedValue({
      ...coverage, status: 'covered', effectiveRtoMinutes: 20, rtoStatus: 'measured',
      lastSuccessfulSnapshotAt: new Date(now - 60_000).toISOString(),
      lastVerifiedFullRestoreAt: new Date(now - 60_000).toISOString(),
      snapshotAt: new Date(now - 3 * 60_000).toISOString(),
      evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null
    });
    renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-overall-status')).toHaveTextContent('Unverified');
    expect(screen.getByTestId('coverage-freshness-status')).toHaveTextContent('Stale');
  });

  it('suppresses green after a background coverage error', async () => {
    const now = Date.now();
    apiMocks.backups.mockResolvedValue([{ ...profile, offsite: false }]);
    apiMocks.backupCoverage.mockResolvedValue({
      ...coverage, status: 'covered', effectiveRtoMinutes: 20, rtoStatus: 'measured',
      lastSuccessfulSnapshotAt: new Date(now).toISOString(), lastVerifiedFullRestoreAt: new Date(now).toISOString(),
      snapshotAt: new Date(now).toISOString(), evidenceScope: 'local', offsiteStatus: 'not_configured', lastOffsiteVerifiedAt: null
    });
    const { client } = renderPage(false);
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'success');
    apiMocks.backupCoverage.mockRejectedValue(new Error('coverage unavailable'));
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.backupCoverage('operator-1', 'default') }); });
    expect(await screen.findByTestId('coverage-overall-status')).toHaveAttribute('data-tone', 'warning');
    expect(screen.getByTestId('coverage-overall-status')).toHaveTextContent('Unverified');
  });

  it('shows manifest-only measurement status without rendering null actuals as success', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{
      ...pending, status: 'Verified', approver: 'operator-1', verifiedAt: '2026-11-27T10:10:00Z'
    }]));
    renderPage(false);
    const table = await screen.findByRole('table', { name: 'Restore approvals and manifest verification' });
    expect(within(table).getByText('Verified')).toBeInTheDocument();
    expect(within(table).getAllByText('Not measured').length).toBeGreaterThanOrEqual(3);
    expect(within(screen.getByTestId('restore-jobs-panel')).getByText(/isolated-manifest verifies manifest hashes and references only/)).toBeInTheDocument();
  });

  it('renders mobile cards and full-width 44px actions', async () => {
    useMobileViewport();
    apiMocks.restoreJobs.mockResolvedValue(restorePage([pending]));
    renderPage();
    const run = await screen.findByRole('button', { name: 'Run component jobs' });
    const request = await screen.findByRole('button', { name: 'Request restore approval' });
    const approve = await screen.findByRole('button', { name: 'Approve manifest verification' });
    expect(run).toHaveStyle({ minHeight: '44px', width: '100%' });
    expect(request).toHaveStyle({ minHeight: '44px', width: '100%' });
    expect(approve).toHaveStyle({ minHeight: '44px', width: '100%' });
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(screen.getByTestId('backup-jobs-mobile-list')).toBeInTheDocument();
    expect(screen.getByTestId('restore-jobs-mobile-list')).toBeInTheDocument();
  });

  it('localizes profile, coverage and approval copy in both locales', async () => {
    apiMocks.restoreJobs.mockResolvedValue(restorePage([{ ...pending, requester: 'operator-1' }]));
    renderPage();
    expect(await screen.findByRole('heading', { name: 'Backup profile' })).toBeInTheDocument();
    expect(await screen.findByText('Target RPO: 15 min')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Components' })).toHaveValue('Postgres full backup, Postgres PITR, RustFS, KeyVault, Offsite copy, and Restore drills');
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('heading', { name: '备份配置' })).toBeInTheDocument();
    expect(screen.getByText('目标 RPO：15分钟')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: '组件' })).toHaveValue('Postgres 全量备份、Postgres PITR、RustFS、KeyVault、异地副本和恢复演练');
    expect(screen.getByText('申请者不能批准自己的恢复请求；需要另一位 Operator 批准。')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });

  it('does not render write controls or call validation for read-only sessions', async () => {
    renderPage(false);
    expect(await screen.findByText('Read-only session: backup and restore writes are unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save profile' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Run component jobs' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request restore approval' })).not.toBeInTheDocument();
    expect(apiMocks.validateBackupProfile).not.toHaveBeenCalled();
  });
});
