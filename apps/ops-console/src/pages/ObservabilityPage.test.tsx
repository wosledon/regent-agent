import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AppThemeProvider } from '@regent/ui-shared';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ObservabilityPage } from './ObservabilityPage';
import i18n from '../lib/i18n';
import { opsQueryKeys } from '../lib/queryKeys';
import {
  alertHistoryEntries, alertPage, alertRecord, evaluationSnapshot, observabilityProfile, silencePage, sloDefinitionPage
} from '../test/observabilityFixtures';
import { statusTimestamp } from '../test/statusFixtures';

const apiMocks = vi.hoisted(() => ({
  observability: vi.fn(), elasticsearch: vi.fn(), listSlos: vi.fn(), getSlo: vi.fn(), deleteSlo: vi.fn(),
  evaluateSlos: vi.fn(), evaluateSloSnapshot: vi.fn(), alerts: vi.fn(), alert: vi.fn(),
  acknowledgeAlert: vi.fn(), resolveAlert: vi.fn(), silenceAlert: vi.fn(), silences: vi.fn(), revokeSilence: vi.fn(),
  saveSlo: vi.fn()
}));
vi.mock('../lib/api', async () => {
  const actual = await vi.importActual<typeof import('../lib/api')>('../lib/api');
  return { ...actual, api: apiMocks };
});

function renderPage(canWrite: boolean, client?: QueryClient, entry = '/observability?workspace=all') {
  const queryClient = client ?? new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={queryClient}><MemoryRouter initialEntries={[entry]}><AppThemeProvider><ObservabilityPage operatorId="operator-1" canWrite={canWrite} /></AppThemeProvider></MemoryRouter></QueryClientProvider>);
}

function section(title: string): HTMLElement {
  const card = screen.getByRole('heading', { name: title }).closest('.MuiCard-root');
  if (!(card instanceof HTMLElement)) throw new Error(`Missing card: ${title}`);
  return card;
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  apiMocks.observability.mockResolvedValue(observabilityProfile());
  apiMocks.elasticsearch.mockResolvedValue({
    configured: true, reachable: true, clusterName: 'local-cluster', status: 'yellow', version: '9.5.0',
    nodes: 1, activePrimaryShards: 3, indices: [{ name: 'regent-audit-2026.11.27', documents: 1234, storeSize: '1.5gb' }],
    checkedAt: statusTimestamp()
  });
  apiMocks.listSlos.mockResolvedValue(sloDefinitionPage());
  apiMocks.getSlo.mockResolvedValue(sloDefinitionPage().items[0]);
  apiMocks.deleteSlo.mockResolvedValue(undefined);
  apiMocks.evaluateSlos.mockResolvedValue(evaluationSnapshot());
  apiMocks.evaluateSloSnapshot.mockResolvedValue(evaluationSnapshot());
  apiMocks.alerts.mockResolvedValue(alertPage());
  apiMocks.alert.mockResolvedValue(alertRecord());
  apiMocks.acknowledgeAlert.mockResolvedValue(undefined);
  apiMocks.resolveAlert.mockResolvedValue(undefined);
  apiMocks.silenceAlert.mockResolvedValue(silencePage().items[0]);
  apiMocks.silences.mockResolvedValue(silencePage());
  apiMocks.revokeSilence.mockResolvedValue(silencePage().items[0]);
  apiMocks.saveSlo.mockResolvedValue(sloDefinitionPage().items[0]);
});

describe('ObservabilityPage', () => {
  it.each(['alerts', 'slos'])('exposes and scrolls to the canonical %s anchor after async content mounts', async id => {
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    renderPage(false, undefined, `/observability#${id}`);
    await screen.findByRole('heading', { name: id === 'alerts' ? 'Active alerts' : 'SLO definitions' });
    expect(document.getElementById(id)).toBeInTheDocument();
    expect(scrollIntoView).toHaveBeenCalled();
  });

  it('opens active alerts by default and switches to the SLO workspace', async () => {
    renderPage(true, undefined, '/observability');
    expect(await screen.findByRole('heading', { name: 'Active alerts' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'SLO definitions' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'SLO definitions' }));
    expect(await screen.findByRole('heading', { name: 'SLO definitions' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Active alerts' })).not.toBeInTheDocument();
  });

  it('loads subsequent cursor pages for alerts, SLOs, evaluations and active silences', async () => {
    const firstAlerts = { ...alertPage(), next_cursor: 'alerts-next', matched_total: 2, truncated: true };
    const secondAlerts = alertPage([alertRecord({ id: 'alert-2', status: 'Resolved', sloName: 'resolved_slo' })]);
    const firstSlos = { ...sloDefinitionPage(), next_cursor: 'slos-next', matched_total: 2, truncated: true };
    const secondSlos = { ...sloDefinitionPage(), items: [{ ...sloDefinitionPage().items[0], name: 'latency_slo', metric: 'api.latency' }], matched_total: 2 };
    const firstEvaluations = { ...evaluationSnapshot(), next_cursor: 'evaluations-next', matched_total: 2, truncated: true };
    const secondEvaluations = { ...evaluationSnapshot(), items: [{ ...evaluationSnapshot().items[0], id: 'eval-2', name: 'latency_evaluation' }], matched_total: 2 };
    const firstSilences = { ...silencePage(), next_cursor: 'silences-next', matched_total: 2, truncated: true };
    const secondSilences = { ...silencePage(), items: [{ ...silencePage().items[0], id: 'silence-2', fingerprint: 'fp-2', reason: 'Second maintenance' }], matched_total: 2 };
    apiMocks.alerts.mockResolvedValueOnce(firstAlerts).mockResolvedValueOnce(secondAlerts);
    apiMocks.listSlos.mockResolvedValueOnce(firstSlos).mockResolvedValueOnce(secondSlos);
    apiMocks.evaluateSlos.mockResolvedValueOnce(firstEvaluations).mockResolvedValueOnce(secondEvaluations);
    apiMocks.silences.mockResolvedValueOnce(firstSilences).mockResolvedValueOnce(secondSilences);
    renderPage(false);

    expect(await screen.findByText('1 active alert on loaded pages')).toBeInTheDocument();
    expect(screen.getByText('2 SLO definitions')).toBeInTheDocument();
    expect(within(section('Active alerts')).getByText('1 loaded · 2 matching')).toBeInTheDocument();
    expect(within(section('SLO definitions')).getByText('1 loaded · 2 matching')).toBeInTheDocument();
    expect(within(section('SLO evaluations')).getByText('1 loaded · 2 matching')).toBeInTheDocument();
    expect(within(section('Active silences')).getByText('1 active on loaded pages · 2 matching silence records')).toBeInTheDocument();

    fireEvent.click(within(section('Active alerts')).getByRole('button', { name: 'Load more' }));
    expect(await within(section('Resolved alert history')).findByText('resolved_slo')).toBeInTheDocument();
    expect(apiMocks.alerts).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: 'alerts-next' }));

    fireEvent.click(within(section('SLO definitions')).getByRole('button', { name: 'Load more' }));
    expect(await within(section('SLO definitions')).findByText('latency_slo')).toBeInTheDocument();
    expect(apiMocks.listSlos).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: 'slos-next' }));

    fireEvent.click(within(section('SLO evaluations')).getByRole('button', { name: 'Load more' }));
    expect(await within(section('SLO evaluations')).findByText('latency_evaluation')).toBeInTheDocument();
    expect(apiMocks.evaluateSlos).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: 'evaluations-next' }));

    fireEvent.click(within(section('Active silences')).getByRole('button', { name: 'Load more' }));
    expect(await within(section('Active silences')).findByText('Second maintenance')).toBeInTheDocument();
    expect(apiMocks.silences).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: 'silences-next' }));
  });

  it('renders no-data evaluations as unknown with nullable metrics, not failed', async () => {
    const snapshot = evaluationSnapshot();
    snapshot.items = [{
      ...snapshot.items[0], actual: null, passed: null, errorBudgetRemaining: null,
      level: 'Unknown', status: 'Unknown', sampleCount: 0, alertSynchronized: false
    }];
    apiMocks.evaluateSlos.mockResolvedValue(snapshot);
    renderPage(false);

    expect((await screen.findAllByText('Unknown')).length).toBeGreaterThan(0);
    expect(screen.getAllByText('Not provided').length).toBeGreaterThanOrEqual(2);
    expect(screen.queryByText('Failed')).not.toBeInTheDocument();
    expect(screen.getByText('Not synchronized')).toBeInTheDocument();
  });

  it('shows the configuration-derived profile as read-only for writers', async () => {
    renderPage(true);
    const profileCard = section('Telemetry profile');

    expect(await within(profileCard).findByText('regent-agent')).toBeInTheDocument();
    expect(within(profileCard).getByText('Profile is read-only. Change external configuration and restart Operations.')).toBeInTheDocument();
    expect(within(profileCard).queryByRole('textbox')).not.toBeInTheDocument();
    expect(within(profileCard).queryByRole('combobox')).not.toBeInTheDocument();
    expect(within(profileCard).queryByRole('button', { name: 'Save profile' })).not.toBeInTheDocument();
  });

  it('lists, edits and deletes SLO definitions with expected versions', async () => {
    renderPage(true);
    expect((await screen.findAllByText('api_availability')).length).toBeGreaterThan(0);
    expect(screen.getByText('api.success')).toBeInTheDocument();
    expect(screen.getAllByText('99%').length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }));
    let dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'SLO target' }), { target: { value: '0.995' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save SLO' }));
    const saveConfirmation = await screen.findByRole('dialog', { name: 'Confirm SLO save' });
    fireEvent.click(within(saveConfirmation).getByRole('button', { name: 'Confirm save' }));
    await waitFor(() => expect(apiMocks.saveSlo).toHaveBeenCalledWith(expect.objectContaining({
      name: 'api_availability', target: 0.995, expectedVersion: 3
    }), expect.objectContaining({ idempotencyKey: expect.any(String) })));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    fireEvent.click(screen.getByRole('button', { name: 'Delete' }));
    dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await waitFor(() => expect(apiMocks.deleteSlo).toHaveBeenCalledWith('api_availability', 3, expect.objectContaining({
      idempotencyKey: expect.any(String)
    })));
  });

  it('recovers from a stale SLO 412 by reloading the latest version', async () => {
    apiMocks.saveSlo.mockRejectedValueOnce({ status: 412, code: 'VERSION_CONFLICT' }).mockResolvedValueOnce({
      ...sloDefinitionPage().items[0], version: 4
    });
    apiMocks.getSlo.mockResolvedValue({ ...sloDefinitionPage().items[0], version: 4 });
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    let dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'SLO target' }), { target: { value: '0.995' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save SLO' }));
    const saveConfirmation = await screen.findByRole('dialog', { name: 'Confirm SLO save' });
    fireEvent.click(within(saveConfirmation).getByRole('button', { name: 'Confirm save' }));
    expect(await within(dialog).findByText('The resource version changed. Refresh the latest version and try again.')).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Confirm SLO save' })).not.toBeInTheDocument());
    fireEvent.click(within(dialog).getByRole('button', { name: 'Reload latest version' }));
    await waitFor(() => expect(apiMocks.getSlo).toHaveBeenCalledWith('api_availability'));
    dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Saving submits version 4/)).toBeInTheDocument();
    expect(within(dialog).getByRole('textbox', { name: 'SLO target' })).toHaveValue('0.995');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save SLO' }));
    const reloadedSaveConfirmation = await screen.findByRole('dialog', { name: 'Confirm SLO save' });
    fireEvent.click(within(reloadedSaveConfirmation).getByRole('button', { name: 'Confirm save' }));
    await waitFor(() => expect(apiMocks.saveSlo).toHaveBeenLastCalledWith(expect.objectContaining({ target: 0.995, expectedVersion: 4 }), expect.any(Object)));
  });

  it('requires and sends a real alert resolution note while preserving impact', async () => {
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: 'Resolve' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Error budget burning/)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Confirm resolution' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Alert resolution note' }), { target: { value: 'Restored after rollback and verified' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm resolution' }));
    await waitFor(() => expect(apiMocks.resolveAlert).toHaveBeenCalledWith('alert-1', 'Restored after rollback and verified', expect.objectContaining({
      idempotencyKey: expect.any(String)
    })));
  });

  it('creates and revokes silences with reason, expiry and stable intents', async () => {
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: 'Silence' }));
    let dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('button', { name: 'Confirm silence' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Silence reason' }), { target: { value: 'Scheduled maintenance window' } });
    fireEvent.mouseDown(within(dialog).getByRole('combobox', { name: 'Silence expiry' }));
    fireEvent.click(await screen.findByRole('option', { name: /30/ }));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm silence' }));
    await waitFor(() => expect(apiMocks.silenceAlert).toHaveBeenCalledWith('fp-1', 'Scheduled maintenance window', 30, expect.objectContaining({
      idempotencyKey: expect.any(String)
    })));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    expect(await screen.findByText('Scheduled maintenance')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Revoke silence' }));
    dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Revoke silence' }));
    await waitFor(() => expect(apiMocks.revokeSilence).toHaveBeenCalledWith('silence-1', expect.objectContaining({
      idempotencyKey: expect.any(String)
    })));
  });

  it('prevents a duplicate active silence for the same fingerprint', async () => {
    apiMocks.silences.mockResolvedValue({
      ...silencePage(), items: [{ ...silencePage().items[0], fingerprint: 'fp-1' }]
    });
    renderPage(true);
    expect(await screen.findByRole('button', { name: 'Silence' })).toBeDisabled();
  });

  it('evaluates only after explicit confirmation and reuses the intent on retry', async () => {
    apiMocks.evaluateSloSnapshot.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(evaluationSnapshot());
    renderPage(true);
    expect(await screen.findByRole('button', { name: 'Evaluate explicitly' })).toBeInTheDocument();
    expect(apiMocks.evaluateSloSnapshot).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Evaluate explicitly' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm evaluation' }));
    await waitFor(() => expect(apiMocks.evaluateSloSnapshot).toHaveBeenCalledTimes(1));
    const firstKey = apiMocks.evaluateSloSnapshot.mock.calls[0][1].idempotencyKey;
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm evaluation' }));
    await waitFor(() => expect(apiMocks.evaluateSloSnapshot).toHaveBeenCalledTimes(2));
    expect(apiMocks.evaluateSloSnapshot.mock.calls[1][1].idempotencyKey).toBe(firstKey);
  });

  it('keeps cached alerts and evaluations visible with stale banners on background errors', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(opsQueryKeys.alertsPage('operator-1'), { pages: [alertPage()], pageParams: [undefined] });
    client.setQueryData(opsQueryKeys.sloEvaluationsPage('operator-1'), { pages: [evaluationSnapshot()], pageParams: [undefined] });
    apiMocks.alerts.mockRejectedValue(new Error('offline'));
    apiMocks.evaluateSlos.mockRejectedValue(new Error('offline'));
    renderPage(true, client);

    expect(await screen.findByText('Error budget burning')).toBeInTheDocument();
    expect(screen.getByText('99.9%')).toBeInTheDocument();
    expect((await screen.findAllByText('Stale')).length).toBeGreaterThanOrEqual(2);
  });

  it('opens alert details with identity, impact, runbook, actors and history', async () => {
    renderPage(false);
    fireEvent.click(await screen.findByRole('button', { name: 'View details' }));
    const dialog = await screen.findByRole('dialog');
    expect(apiMocks.alert).toHaveBeenCalledWith('alert-1');
    expect(within(dialog).getByText('tenant-a')).toBeInTheDocument();
    expect(within(dialog).getByText('regent-agent')).toBeInTheDocument();
    expect(within(dialog).getByText('fp-1')).toBeInTheDocument();
    expect(within(dialog).getByText('observability://runbook/api_availability')).toBeInTheDocument();
    expect(within(dialog).getByText('Alert history')).toBeInTheDocument();
    expect(within(dialog).getAllByText('Error budget burning').length).toBeGreaterThan(0);
  });

  it('localizes real alert history fixtures without Unknown in either locale', async () => {
    apiMocks.alert.mockResolvedValue(alertRecord({ history: alertHistoryEntries() }));
    renderPage(false);
    fireEvent.click(await screen.findByRole('button', { name: 'View details' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Silence created/)).toBeInTheDocument();
    expect(within(dialog).getByText(/Automatically resolved by system/)).toBeInTheDocument();
    expect(within(dialog).queryByText('Unknown')).not.toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(within(dialog).getByText(/已创建静默/)).toBeInTheDocument();
    expect(within(dialog).getByText(/系统自动解决/)).toBeInTheDocument();
    expect(within(dialog).queryByText('未知')).not.toBeInTheDocument();
  });

  it('localizes alert level and status in the zh-CN resolution dialog', async () => {
    await i18n.changeLanguage('zh-CN');
    renderPage(true);
    fireEvent.click(await screen.findByRole('button', { name: '解决' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('级别 2')).toBeInTheDocument();
    expect(within(dialog).getByText('触发中')).toBeInTheDocument();
    expect(within(dialog).queryByText('L2')).not.toBeInTheDocument();
    expect(within(dialog).queryByText('Firing')).not.toBeInTheDocument();
  });

  it('uses mobile cards with full-width 44px alert actions', async () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 500 });
    renderPage(true);
    fireEvent(window, new Event('resize'));
    const cards = await screen.findByTestId('alerts-mobile-list');
    expect(within(cards).getByRole('button', { name: 'Acknowledge' })).toHaveStyle({ width: '100%', minHeight: '44px' });
    expect(within(cards).getByRole('button', { name: 'Resolve' })).toHaveStyle({ width: '100%', minHeight: '44px' });
  });

  it('keeps initial evaluation errors scoped to their region', async () => {
    apiMocks.evaluateSlos.mockRejectedValue(new Error('SLO evaluations unavailable: private detail'));
    renderPage(true);
    expect(await screen.findByText(i18n.t('common.errors.unexpected'))).toBeInTheDocument();
    expect(screen.queryByText(/SLO evaluations unavailable/)).not.toBeInTheDocument();
    expect(screen.queryByText('No SLO evaluations')).not.toBeInTheDocument();
    expect(await screen.findByText('Error budget burning')).toBeInTheDocument();
  });

  it('shows freshness indicators and switches both locales without changing domain data', async () => {
    renderPage(false);
    expect(await screen.findByRole('heading', { name: 'Observability' })).toBeInTheDocument();
    expect(await screen.findByText(/Alert snapshot:/)).toBeInTheDocument();
    expect(await screen.findByText(/Evaluation snapshot:/)).toBeInTheDocument();
    expect(await screen.findByText(/Profile cache loaded:/)).toBeInTheDocument();
    expect(await screen.findByText(/Elasticsearch checked:/)).toBeInTheDocument();
    expect(screen.getByText('regent-agent')).toBeInTheDocument();
    expect(screen.getByText('50%')).toBeInTheDocument();
    expect(screen.getByText('Error budget burning')).toBeInTheDocument();
    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('heading', { level: 1, name: '可观测性' })).toBeInTheDocument();
    expect(screen.getByText('regent-agent')).toBeInTheDocument();
    expect(screen.getByText('可连接')).toBeInTheDocument();
    expect(screen.getByText('50%')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });
});
