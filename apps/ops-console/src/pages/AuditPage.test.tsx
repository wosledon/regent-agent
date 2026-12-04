import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AppThemeProvider } from '@regent/ui-shared';
import { MemoryRouter, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuditPage } from './AuditPage';
import { ApiError, type OpsAuditDetail, type OpsAuditEvidence, type OpsAuditPage, type OpsAuditSummary } from '../lib/api';
import i18n from '../lib/i18n';
import { opsQueryKeys } from '../lib/queryKeys';

const apiMocks = vi.hoisted(() => ({ audit: vi.fn(), auditDetail: vi.fn() }));
vi.mock('../lib/api', async importOriginal => {
  const actual = await importOriginal<typeof import('../lib/api')>();
  return { ...actual, api: apiMocks };
});

const auditRow: OpsAuditSummary = {
  id: 'audit-1',
  operator_id: 'operator-42',
  action: 'Tenant.Suspended',
  target: 'tenant-alpha',
  tenant_id: 'tenant-alpha',
  created_at: '2026-11-25T10:00:00Z',
  request_id: 'request-1',
  before_status: 'Active',
  after_status: 'Suspended',
  reason_recorded: true
};

const auditPage: OpsAuditPage = {
  items: [auditRow],
  next_cursor: null,
  snapshot_at: '2026-11-25T10:01:00Z',
  matched_total: 1,
  truncated: false
};

const auditDetail: OpsAuditDetail = {
  ...auditRow,
  schema_version: 1,
  reason_sha256: 'a'.repeat(64),
  evidence: {
    kind: 'backup',
    tenant_id: 'tenant-alpha',
    profile_id: 'profile-1',
    profile_version: 3,
    backup_set_id: 'backup-set-1',
    components: ['postgres', 'rustfs'],
    evidence_sha256: 'b'.repeat(64),
    verification_mode: 'isolated-manifest',
    backup_target_sha256: 'c'.repeat(64),
    report_ref: 'evidence://reports/restore-1'
  }
};

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname}{location.search}</output>;
}

function ExternalFilterProbe() {
  const navigate = useNavigate();
  const location = useLocation();
  const preserveFilters = () => {
    const next = new URLSearchParams(location.search);
    next.set('action', 'external');
    navigate(`/audit?${next.toString()}`);
  };
  return <>
    <button onClick={() => navigate('/audit?operator=active&action=external')}>Set external text filter</button>
    <button onClick={preserveFilters}>Set external timestamp context</button>
    <button onClick={() => navigate('/audit?from=2026-12-01T00:00:00Z')}>Set external timestamp</button>
    <button onClick={() => navigate('/audit?operator=active&from=not-a-timestamp')}>Set external invalid timestamp</button>
    <button onClick={() => navigate('/audit?from=2026-11-01T00:00:00Z&to=2026-11-01T00:00:04Z')}>Set external timestamp boundary</button>
  </>;
}

function renderPage(entry = '/audit', client = new QueryClient({ defaultOptions: { queries: { retry: false } } })) {
  const view = render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[entry]}>
        <AppThemeProvider><LocationProbe /><ExternalFilterProbe /><AuditPage operatorId="operator-1" /></AppThemeProvider>
      </MemoryRouter>
    </QueryClientProvider>
  );
  return { client, ...view };
}

function currentParams() {
  const location = screen.getByTestId('location').textContent ?? '';
  return new URLSearchParams(location.split('?')[1] ?? '');
}

function expectAuditQuery(query: Record<string, unknown>) {
  expect(apiMocks.audit).toHaveBeenLastCalledWith(query, { signal: expect.any(AbortSignal) });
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

function blobText(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error);
    reader.readAsText(blob);
  });
}

async function chooseSelect(label: string, option: string) {
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: label }));
  fireEvent.click(await screen.findByRole('option', { name: option }));
}

beforeEach(async () => {
  await i18n.changeLanguage('en-US');
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
  apiMocks.audit.mockReset();
  apiMocks.auditDetail.mockReset();
  apiMocks.audit.mockResolvedValue(auditPage);
  apiMocks.auditDetail.mockResolvedValue(auditDetail);
});

afterEach(() => {
  vi.restoreAllMocks();
  Reflect.deleteProperty(URL, 'createObjectURL');
  Reflect.deleteProperty(URL, 'revokeObjectURL');
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1024 });
});

describe('AuditPage server-side list state', () => {
  it('restores and normalizes every supported URL field', async () => {
    renderPage('/audit?operator=+Operator-42+&action=+Tenant.Suspended+&target=+ALPHA+&requestId=+Request-1+&tenantId=+Tenant-A+&from=2026-11-01T00%3A00%3A00Z&to=2026-12-01T00%3A00%3A00.123%2B00%3A00&sort=ACTION&direction=ASC&cursor=cursor-2&previous=&previous=cursor-1&page=3');

    expect(await screen.findByText('operator-42')).toBeInTheDocument();
    await waitFor(() => expectAuditQuery({
      operator: 'operator-42',
      action: 'tenant.suspended',
      target: 'alpha',
      requestId: 'Request-1',
      tenantId: 'Tenant-A',
      from: '2026-11-01T00:00:00Z',
      to: '2026-12-01T00:00:00.123+00:00',
      sort: 'action',
      direction: 'asc',
      cursor: 'cursor-2'
    }));
    expect(screen.getByRole('textbox', { name: 'Operator' })).toHaveValue('operator-42');
    expect(screen.getByRole('textbox', { name: 'Action' })).toHaveValue('tenant.suspended');
    expect(screen.getByRole('textbox', { name: 'Target' })).toHaveValue('alpha');
    expect(screen.getByLabelText('From (UTC)')).toHaveValue('2026-11-01T00:00:00Z');
    expect(screen.getByText('Page 3')).toBeInTheDocument();
  });

  it.each([
    { label: 'Operator', parameter: 'operator', draft: 'OPERATOR-42', canonical: 'operator-42' },
    { label: 'Action', parameter: 'action', draft: 'TENANT.SUSPENDED', canonical: 'tenant.suspended' },
    { label: 'Target', parameter: 'target', draft: 'TENANT-ALPHA', canonical: 'tenant-alpha' }
  ])('treats case-only $label edits as canonical no-ops on a cursor page', async ({ label, parameter, draft, canonical }) => {
    renderPage('/audit?operator=operator-42&action=tenant.suspended&target=tenant-alpha&cursor=cursor-2&previous=&previous=cursor-1&page=3');
    await screen.findByText('operator-42');
    const input = screen.getByRole('textbox', { name: label });
    await waitFor(() => expect(input).toHaveValue(canonical));
    const urlBefore = screen.getByTestId('location').textContent;
    const queryCount = apiMocks.audit.mock.calls.length;

    fireEvent.change(input, { target: { value: draft } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));

    await waitFor(() => expect(input).toHaveValue(canonical));
    expect(screen.getByTestId('location').textContent).toBe(urlBefore);
    expect(currentParams().get(parameter)).toBe(canonical);
    expect(currentParams().get('cursor')).toBe('cursor-2');
    expect(currentParams().getAll('previous')).toEqual(['', 'cursor-1']);
    expect(currentParams().get('page')).toBe('3');
    expect(screen.getByText('Page 3')).toBeInTheDocument();
    expect(apiMocks.audit).toHaveBeenCalledTimes(queryCount);
    expect(screen.getByRole('button', { name: 'Apply filters' })).toBeDisabled();
  });

  it('resets cursor, previous, page and event on filter, sort and direction changes', async () => {
    renderPage('/audit?operator=old&cursor=current&previous=&page=2&event=audit-1');
    const dialog = await screen.findByRole('dialog', { name: 'Audit event: audit-1' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Close' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    fireEvent.change(screen.getByRole('textbox', { name: 'Operator' }), { target: { value: 'new' } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expect(currentParams().get('operator')).toBe('new'));
    expect(currentParams().has('cursor')).toBe(false);
    expect(currentParams().has('previous')).toBe(false);
    expect(currentParams().has('event')).toBe(false);
    expect(currentParams().get('page')).toBe('1');

    await chooseSelect('Sort', 'Target');
    expect(currentParams().get('sort')).toBe('target');
    expect(currentParams().get('page')).toBe('1');
    await chooseSelect('Sort direction', 'Ascending');
    expect(currentParams().get('direction')).toBe('asc');
    expect(currentParams().has('event')).toBe(false);
  });

  it('pages forward and backward with URL cursor history', async () => {
    apiMocks.audit.mockImplementation(async query => ({
      ...auditPage,
      items: [{ ...auditRow, id: query.cursor ? 'audit-2' : 'audit-1' }],
      next_cursor: query.cursor ? null : 'next-cursor'
    }));
    renderPage();
    await screen.findByText('operator-42');

    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(apiMocks.audit).toHaveBeenLastCalledWith(
      expect.objectContaining({ cursor: 'next-cursor' }),
      { signal: expect.any(AbortSignal) }
    ));
    expect(currentParams().getAll('previous')).toEqual(['']);
    expect(currentParams().get('cursor')).toBe('next-cursor');
    expect(currentParams().get('page')).toBe('2');

    await waitFor(() => expect(screen.getByRole('button', { name: 'Previous' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Previous' }));
    expect(await screen.findByText('operator-42')).toBeInTheDocument();
    expect(currentParams().has('previous')).toBe(false);
    expect(currentParams().has('cursor')).toBe(false);
    expect(currentParams().get('page')).toBe('1');
  });

  it('shows matched totals, truncation, snapshots and foreground freshness', async () => {
    apiMocks.audit.mockResolvedValue({ ...auditPage, matched_total: 7, truncated: true });
    renderPage();
    expect(await screen.findByText('7 matching · 1 on this page')).toBeInTheDocument();
    expect(screen.getByText('Results are truncated.')).toBeInTheDocument();
    expect(screen.getByText(/Server snapshot:/)).toBeInTheDocument();
    expect(screen.getByText(/Browser data updated:/)).toBeInTheDocument();
    expect(screen.getByText('Fresh')).toBeInTheDocument();
    expect(screen.getByText('Polled snapshot; not a live stream.')).toBeInTheDocument();
  });

  it('manually refreshes the current server query', async () => {
    renderPage();
    await screen.findByText('operator-42');
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }));
    await waitFor(() => expect(apiMocks.audit).toHaveBeenCalledTimes(2));
  });

  it('keeps initial loading exclusive from empty and zero-result states', async () => {
    const pending = deferred<OpsAuditPage>();
    apiMocks.audit.mockReturnValue(pending.promise);
    renderPage();

    expect(screen.getByRole('status', { name: 'Loading…' })).toBeInTheDocument();
    expect(screen.queryByText('No operations yet')).not.toBeInTheDocument();
    expect(screen.queryByText('No matching audit records')).not.toBeInTheDocument();
    expect(screen.queryByText('0 matching · 0 on this page')).not.toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();

    await act(async () => pending.resolve(auditPage));
    expect(await screen.findByText('operator-42')).toBeInTheDocument();
    expect(screen.getByText('1 matching · 1 on this page')).toBeInTheDocument();
  });

  it('keeps initial errors exclusive from empty and zero-result states', async () => {
    apiMocks.audit.mockRejectedValue(new ApiError(503, 'UNAVAILABLE'));
    renderPage();

    expect(await screen.findByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.queryByText('No operations yet')).not.toBeInTheDocument();
    expect(screen.queryByText('No matching audit records')).not.toBeInTheDocument();
    expect(screen.queryByText('0 matching · 0 on this page')).not.toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('marks previous-query placeholder rows stale rather than fresh', async () => {
    renderPage();
    await screen.findByText('operator-42');
    const pending = deferred<OpsAuditPage>();
    apiMocks.audit.mockImplementationOnce(() => pending.promise);

    fireEvent.change(screen.getByRole('textbox', { name: 'Operator' }), { target: { value: 'operator-99' } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));

    expect(await screen.findByText('Updating audit results…')).toBeInTheDocument();
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(screen.getAllByText('Stale').length).toBeGreaterThan(0);
    expect(screen.queryByText('Fresh')).not.toBeInTheDocument();

    await act(async () => pending.resolve({ ...auditPage, items: [{ ...auditRow, operator_id: 'operator-99' }] }));
  });

  it('marks aged cached rows stale while refreshing', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(opsQueryKeys.audit('operator-1', {}), auditPage, { updatedAt: Date.now() - 120_000 });
    const pending = deferred<OpsAuditPage>();
    apiMocks.audit.mockReturnValue(pending.promise);
    renderPage('/audit', client);

    expect(await screen.findByText('operator-42')).toBeInTheDocument();
    expect(screen.getAllByText('Stale').length).toBeGreaterThan(0);
    expect(screen.queryByText('Fresh')).not.toBeInTheDocument();

    await act(async () => pending.resolve(auditPage));
  });
});

describe('AuditPage resilience and detail lifecycle', () => {
  it('renders a deep-linked drawer immediately and closes only the event parameter', async () => {
    const pendingDetail = deferred<OpsAuditDetail>();
    apiMocks.auditDetail.mockReturnValue(pendingDetail.promise);
    renderPage('/audit?operator=operator-42&cursor=current&previous=&page=2&event=audit-1');

    const dialog = await screen.findByRole('dialog', { name: 'Audit event: audit-1' });
    expect(within(dialog).getByText('Loading…')).toBeInTheDocument();
    await act(async () => pendingDetail.resolve(auditDetail));

    expect(await within(dialog).findByText('Originating request ID')).toBeInTheDocument();
    expect(within(dialog).getByText('request-1')).toBeInTheDocument();
    expect(within(dialog).getByText('Reason SHA-256')).toBeInTheDocument();
    expect(within(dialog).getByText('a'.repeat(64))).toBeInTheDocument();
    expect(within(dialog).getByText('Before status')).toBeInTheDocument();
    expect(within(dialog).getByText('After status')).toBeInTheDocument();
    expect(within(dialog).getByText('profile-1')).toBeInTheDocument();
    expect(within(dialog).getByText('evidence://reports/restore-1')).toBeInTheDocument();
    expect(within(dialog).getByText('Raw free text, tamper-evident integrity verification, and audit-read access history are unavailable.')).toBeInTheDocument();
    expect(within(dialog).queryByText('raw reason')).not.toBeInTheDocument();

    fireEvent.click(within(dialog).getByRole('button', { name: 'Close' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(currentParams().get('operator')).toBe('operator-42');
    expect(currentParams().get('cursor')).toBe('current');
    expect(currentParams().getAll('previous')).toEqual(['']);
    expect(currentParams().get('page')).toBe('2');
    expect(currentParams().has('event')).toBe(false);
  });

  it('opens a row detail without changing list state', async () => {
    renderPage('/audit?action=Tenant.Suspended&cursor=current&previous=&page=2');
    fireEvent.click(await screen.findByRole('button', { name: 'View details' }));
    expect(await screen.findByRole('dialog', { name: 'Audit event: audit-1' })).toBeInTheDocument();
    expect(currentParams().get('action')).toBe('tenant.suspended');
    expect(currentParams().get('cursor')).toBe('current');
    expect(currentParams().getAll('previous')).toEqual(['']);
    expect(currentParams().get('page')).toBe('2');
    expect(currentParams().get('event')).toBe('audit-1');
  });

  it('keeps cached rows with an inline stale warning after a background error', async () => {
    const { client } = renderPage();
    await screen.findByText('operator-42');
    apiMocks.audit.mockRejectedValue({ status: 503, message: 'private backend detail' });
    await act(async () => { await client.invalidateQueries({ queryKey: opsQueryKeys.audit('operator-1') }); });

    expect((await screen.findAllByText('Stale')).length).toBeGreaterThan(0);
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(screen.getByText('The service is temporarily unavailable. Please try again later.')).toBeInTheDocument();
    expect(screen.queryByText(/private backend detail/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
  });

  it('shows placeholder updating state and disables export and detail actions while fetching', async () => {
    renderPage();
    await screen.findByText('operator-42');
    const pending = deferred<OpsAuditPage>();
    apiMocks.audit.mockImplementationOnce(() => pending.promise);

    fireEvent.change(screen.getByRole('textbox', { name: 'Operator' }), { target: { value: 'operator-99' } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    expect(await screen.findByText('Updating audit results…')).toBeInTheDocument();
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Export current page (CSV)' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'View details' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeDisabled();

    await act(async () => pending.resolve({ ...auditPage, items: [{ ...auditRow, operator_id: 'operator-99' }] }));
    expect(await screen.findByText('operator-99')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Export current page (CSV)' })).toBeEnabled());
  });

  it('preserves an invalid timestamp draft and its active filter with localized feedback', async () => {
    await i18n.changeLanguage('zh-CN');
    renderPage('/audit?from=2026-11-01T00:00:00Z');
    await screen.findByText('operator-42');

    fireEvent.change(screen.getByRole('textbox', { name: '开始时间（UTC）' }), { target: { value: 'not-a-timestamp' } });
    expect(await screen.findByText('请输入有效的 UTC 时间，例如 2026-11-25T10:00:00Z。')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: '开始时间（UTC）' })).toHaveValue('not-a-timestamp');
    expect(currentParams().get('from')).toBe('2026-11-01T00:00:00Z');
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expectAuditQuery({ from: '2026-11-01T00:00:00Z' });

    fireEvent.click(screen.getByRole('button', { name: 'Set external timestamp' }));
    await waitFor(() => expect(screen.getByRole('textbox', { name: '开始时间（UTC）' })).toHaveValue('2026-12-01T00:00:00Z'));
    expect(screen.queryByText('请输入有效的 UTC 时间，例如 2026-11-25T10:00:00Z。')).not.toBeInTheDocument();
  });

  it('keeps timestamp focus and commits once after multiple valid intermediate edits', async () => {
    const initialFrom = '2026-11-01T00:00:00Z';
    const committedFrom = '2026-11-04T00:00:00.1234567Z';
    const committedDraft = ` ${committedFrom} `;
    renderPage(`/audit?from=${encodeURIComponent(initialFrom)}`);
    await screen.findByText('operator-42');

    const fromInput = screen.getByRole('textbox', { name: 'From (UTC)' });
    fromInput.focus();
    expect(fromInput).toHaveFocus();

    fireEvent.change(fromInput, { target: { value: '2026-11-02T00:00:00Z' } });
    fireEvent.change(fromInput, { target: { value: '2026-11-03T00:00:00Z' } });
    fireEvent.change(fromInput, { target: { value: committedDraft } });

    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expect(currentParams().get('from')).toBe(initialFrom);
    expect(screen.getByRole('textbox', { name: 'From (UTC)' })).toBe(fromInput);
    expect(fromInput).toHaveFocus();

    fireEvent.keyDown(fromInput, { key: 'Enter', code: 'Enter' });

    await waitFor(() => expectAuditQuery({ from: committedFrom }));
    expect(apiMocks.audit).toHaveBeenCalledTimes(2);
    expect(currentParams().get('from')).toBe(committedFrom);
    expect(screen.getByRole('textbox', { name: 'From (UTC)' })).toBe(fromInput);
    expect(fromInput).toHaveValue(committedFrom);
    expect(fromInput).toHaveFocus();

    fireEvent.blur(fromInput);
    expect(apiMocks.audit).toHaveBeenCalledTimes(2);
  });

  it.each([
    { name: 'inverted', field: 'From (UTC)', value: '2026-11-04T00:00:00Z', activeFrom: '2026-11-01T00:00:00Z', activeTo: '2026-11-01T00:00:00.0000002Z' },
    { name: 'equal at 100ns precision', field: 'To (UTC)', value: '2026-11-01T00:00:00.0000001+00:00', activeFrom: '2026-11-01T00:00:00.0000001Z', activeTo: '2026-11-01T00:00:00.0000002Z' }
  ])('preserves $name timestamp drafts without broadening the active query', async ({ field, value, activeFrom, activeTo }) => {
    renderPage(`/audit?from=${encodeURIComponent(activeFrom)}&to=${encodeURIComponent(activeTo)}`);
    await screen.findByText('operator-42');

    fireEvent.change(screen.getByRole('textbox', { name: field }), { target: { value } });
    expect(await screen.findByText('The start time must be earlier than the end time.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: field })).toHaveValue(value);
    expect(currentParams().get('from')).toBe(activeFrom);
    expect(currentParams().get('to')).toBe(activeTo);
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expectAuditQuery({ from: activeFrom, to: activeTo });

    fireEvent.click(screen.getByRole('button', { name: 'Set external timestamp context' }));
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Action' })).toHaveValue('external'));
    expect(screen.getByRole('textbox', { name: field })).toHaveValue(value);
    expect(screen.getByText('The start time must be earlier than the end time.')).toBeInTheDocument();
    expectAuditQuery({ action: 'external', from: activeFrom, to: activeTo });
  });

  it('fails closed for an initially malformed timestamp and preserves the localized raw URL state', async () => {
    await i18n.changeLanguage('zh-CN');
    renderPage('/audit?from=not-a-timestamp');

    expect(await screen.findByText('请输入有效的 UTC 时间，例如 2026-11-25T10:00:00Z。')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: '开始时间（UTC）' })).toHaveValue('not-a-timestamp');
    expect(currentParams().get('from')).toBe('not-a-timestamp');
    expect(screen.getByRole('button', { name: '刷新' })).toBeDisabled();
    expect(apiMocks.audit).not.toHaveBeenCalled();
  });

  it('fails closed when external navigation introduces an invalid timestamp', async () => {
    renderPage('/audit?operator=active');
    await screen.findByText('operator-42');

    fireEvent.click(screen.getByRole('button', { name: 'Set external invalid timestamp' }));

    expect(await screen.findByText('Enter a valid UTC timestamp, for example 2026-11-25T10:00:00Z.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'From (UTC)' })).toHaveValue('not-a-timestamp');
    expect(currentParams().get('operator')).toBe('active');
    expect(currentParams().get('from')).toBe('not-a-timestamp');
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expectAuditQuery({ operator: 'active' });
  });

  it('fails closed for unsafe text while preserving the raw URL value and localized field error', async () => {
    await i18n.changeLanguage('zh-CN');
    renderPage('/audit?operator=bad%00operator');

    expect(await screen.findByText('筛选内容包含无效字符。')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Operator' })).toHaveAttribute('aria-invalid', 'true');
    expect(currentParams().get('operator')).toBe('bad\u0000operator');
    expect(apiMocks.audit).not.toHaveBeenCalled();
  });

  it.each([
    { order: 'timestamp before text', timestampFirst: true },
    { order: 'text before timestamp', timestampFirst: false }
  ])('repairs mixed invalid URL filters $order without querying until all fields are valid', async ({ timestampFirst }) => {
    await i18n.changeLanguage('zh-CN');
    const overlongOperator = 'x'.repeat(201);
    const validFrom = '2026-11-01T00:00:00.1234567Z';
    renderPage(`/audit?operator=${overlongOperator}&from=not-a-timestamp`);

    const operatorInput = screen.getByRole('textbox', { name: 'Operator' });
    const fromInput = screen.getByRole('textbox', { name: '开始时间（UTC）' });
    const textError = '不能超过 200 个字符。';
    const timestampError = '请输入有效的 UTC 时间，例如 2026-11-25T10:00:00Z。';
    expect(screen.getByText(textError)).toBeInTheDocument();
    expect(screen.getByText(timestampError)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '刷新' })).toBeDisabled();
    expect(apiMocks.audit).not.toHaveBeenCalled();

    const repairText = () => {
      fireEvent.change(operatorInput, { target: { value: ' Fixed-Operator ' } });
      fireEvent.click(screen.getByRole('button', { name: '应用筛选' }));
    };
    const repairTimestamp = () => {
      fireEvent.change(fromInput, { target: { value: validFrom } });
      fireEvent.blur(fromInput);
    };

    if (timestampFirst) {
      repairTimestamp();
      await waitFor(() => expect(currentParams().get('from')).toBe(validFrom));
      expect(currentParams().get('operator')).toBe(overlongOperator);
      expect(fromInput).toHaveValue(validFrom);
      expect(operatorInput).toHaveValue(overlongOperator);
      expect(screen.getByText(textError)).toBeInTheDocument();
      expect(screen.queryByText(timestampError)).not.toBeInTheDocument();
      expect(screen.getByRole('button', { name: '刷新' })).toBeDisabled();
      expect(apiMocks.audit).not.toHaveBeenCalled();
      repairText();
    } else {
      repairText();
      await waitFor(() => expect(currentParams().get('operator')).toBe('fixed-operator'));
      expect(currentParams().get('from')).toBe('not-a-timestamp');
      expect(operatorInput).toHaveValue('fixed-operator');
      expect(fromInput).toHaveValue('not-a-timestamp');
      expect(screen.queryByText(textError)).not.toBeInTheDocument();
      expect(screen.getByText(timestampError)).toBeInTheDocument();
      expect(screen.getByRole('button', { name: '刷新' })).toBeDisabled();
      expect(apiMocks.audit).not.toHaveBeenCalled();
      repairTimestamp();
    }

    await waitFor(() => expectAuditQuery({ operator: 'fixed-operator', from: validFrom }));
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expect(currentParams().get('operator')).toBe('fixed-operator');
    expect(currentParams().get('from')).toBe(validFrom);
    expect(operatorInput).toHaveValue('fixed-operator');
    expect(fromInput).toHaveValue(validFrom);
    expect(screen.queryByText(textError)).not.toBeInTheDocument();
    expect(screen.queryByText(timestampError)).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: '刷新' })).toBeEnabled());
  });

  it.each([
    { label: 'Operator', parameter: 'operator', value: 'x'.repeat(201), maximumLength: 200 },
    { label: 'Target', parameter: 'target', value: 'x'.repeat(501), maximumLength: 500 }
  ])('fails closed for an overlong external $label filter', async ({ label, parameter, value, maximumLength }) => {
    renderPage(`/audit?${parameter}=${value}`);

    expect(await screen.findByText(`Use no more than ${maximumLength} characters.`)).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: label })).toHaveValue(value);
    expect(screen.getByRole('textbox', { name: label })).toHaveAttribute('aria-invalid', 'true');
    expect(currentParams().get(parameter)).toBe(value);
    expect(apiMocks.audit).not.toHaveBeenCalled();
  });

  it.each([
    { name: 'inverted', from: '2026-11-02T00:00:00Z', to: '2026-11-01T00:00:00Z' },
    { name: 'equal at 100ns precision', from: '2026-11-01T00:00:00.0000001Z', to: '2026-11-01T00:00:00.0000001+00:00' }
  ])('fails closed for an initially $name timestamp range without discarding either boundary', async ({ from, to }) => {
    renderPage(`/audit?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`);

    expect(await screen.findByText('The start time must be earlier than the end time.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'From (UTC)' })).toHaveValue(from);
    expect(screen.getByRole('textbox', { name: 'To (UTC)' })).toHaveValue(to);
    expect(currentParams().get('from')).toBe(from);
    expect(currentParams().get('to')).toBe(to);
    expect(apiMocks.audit).not.toHaveBeenCalled();
  });

  it('resets both timestamp drafts atomically when an external boundary change makes an invalid draft usable', async () => {
    const from = '2026-11-01T00:00:00Z';
    const to = '2026-11-01T00:00:02Z';
    const invalidDraftFrom = '2026-11-01T00:00:03Z';
    const externalTo = '2026-11-01T00:00:04Z';
    renderPage(`/audit?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`);
    await screen.findByText('operator-42');

    fireEvent.change(screen.getByRole('textbox', { name: 'From (UTC)' }), { target: { value: invalidDraftFrom } });
    expect(screen.getByText('The start time must be earlier than the end time.')).toBeInTheDocument();
    expect(currentParams().get('from')).toBe(from);
    expect(currentParams().get('to')).toBe(to);
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole('button', { name: 'Set external timestamp boundary' }));

    await waitFor(() => expect(screen.getByRole('textbox', { name: 'From (UTC)' })).toHaveValue(from));
    expect(screen.getByRole('textbox', { name: 'To (UTC)' })).toHaveValue(externalTo);
    expect(screen.queryByText('The start time must be earlier than the end time.')).not.toBeInTheDocument();
    expect(currentParams().get('from')).toBe(from);
    expect(currentParams().get('to')).toBe(externalTo);
    expectAuditQuery({ from, to: externalTo });
  });

  it.each([
    { label: 'Operator', parameter: 'operator', maximumLength: 200 },
    { label: 'Action', parameter: 'action', maximumLength: 200 },
    { label: 'Target', parameter: 'target', maximumLength: 500 },
    { label: 'Request ID', parameter: 'requestId', maximumLength: 200 },
    { label: 'Tenant ID', parameter: 'tenantId', maximumLength: 200 }
  ])('enforces the $label text limit at input and Apply time', async ({ label, parameter, maximumLength }) => {
    renderPage(`/audit?${parameter}=active`);
    await screen.findByText('operator-42');
    const input = screen.getByRole('textbox', { name: label });
    const overlong = 'x'.repeat(maximumLength + 1);
    const error = `Use no more than ${maximumLength} characters.`;

    expect(input).toHaveAttribute('maxlength', String(maximumLength));
    fireEvent.change(input, { target: { value: overlong } });
    expect(input).toHaveValue(overlong);
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText(error)).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expect(currentParams().get(parameter)).toBe('active');
    expectAuditQuery({ [parameter]: 'active' });

    fireEvent.change(input, { target: { value: 'x'.repeat(maximumLength) } });
    expect(screen.queryByText(error)).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expectAuditQuery({ [parameter]: 'x'.repeat(maximumLength) }));
  });

  it('keeps text validation errors visible while unrelated external URL changes synchronize', async () => {
    renderPage('/audit?operator=active');
    await screen.findByText('operator-42');
    const overlong = 'x'.repeat(201);

    fireEvent.change(screen.getByRole('textbox', { name: 'Operator' }), { target: { value: overlong } });
    expect(screen.getByText('Use no more than 200 characters.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Set external text filter' }));

    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Action' })).toHaveValue('external'));
    expect(screen.getByRole('textbox', { name: 'Operator' })).toHaveValue(overlong);
    expect(screen.getByText('Use no more than 200 characters.')).toBeInTheDocument();
    expectAuditQuery({ operator: 'active', action: 'external' });
  });

  it.each(['.', '..'])('rejects the %s audit event deep link without requesting a detail', async eventId => {
    renderPage(`/audit?event=${encodeURIComponent(eventId)}`);
    await screen.findByText('operator-42');

    await waitFor(() => expect(currentParams().has('event')).toBe(false));
    expect(screen.getByTestId('location')).toHaveTextContent(/^\/audit\?/);
    expect(apiMocks.auditDetail).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('bounds text-filter requests and cancels the superseded query', async () => {
    const pending = deferred<OpsAuditPage>();
    let firstSignal: AbortSignal | undefined;
    apiMocks.audit.mockImplementationOnce((_query, options) => {
      firstSignal = options.signal;
      return pending.promise;
    });
    renderPage();
    await waitFor(() => expect(apiMocks.audit).toHaveBeenCalledTimes(1));

    fireEvent.change(screen.getByRole('textbox', { name: 'Operator' }), { target: { value: 'operator-9' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Action' }), { target: { value: 'tenant.suspended' } });
    expect(apiMocks.audit).toHaveBeenCalledTimes(1);
    expect(currentParams().has('operator')).toBe(false);

    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expect(apiMocks.audit).toHaveBeenCalledTimes(2));
    expect(firstSignal?.aborted).toBe(true);
    expectAuditQuery({ operator: 'operator-9', action: 'tenant.suspended' });

    await act(async () => pending.resolve(auditPage));
  });

  it('offers a localized reset to the first page for INVALID_CURSOR', async () => {
    apiMocks.audit.mockImplementation(async query => {
      if (query.cursor === 'expired') throw { status: 400, code: 'INVALID_CURSOR', requestId: 'cursor-request' };
      return auditPage;
    });
    renderPage('/audit?cursor=expired&previous=&page=2');

    expect(await screen.findByText('The pagination snapshot expired or is invalid. Reset to the first page.')).toBeInTheDocument();
    expect(screen.getByText('Request ID: cursor-request')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Reset to first page' }));
    await waitFor(() => expect(apiMocks.audit.mock.calls.at(-1)?.[0]).not.toHaveProperty('cursor'));
    expect(currentParams().has('cursor')).toBe(false);
    expect(currentParams().has('previous')).toBe(false);
    expect(currentParams().get('page')).toBe('1');
  });

  it.each([
    { source: 'header-derived', error: new ApiError(500, 'INTERNAL_ERROR', 'header-request'), requestId: 'header-request' },
    { source: 'body-normalized', error: { status: 500, code: 'INTERNAL_ERROR', requestId: 'body-request', message: 'private detail' }, requestId: 'body-request' }
  ])('displays the $source list request ID', async ({ error, requestId }) => {
    apiMocks.audit.mockRejectedValue(error);
    renderPage();
    expect(await screen.findByText(`Request ID: ${requestId}`)).toBeInTheDocument();
    expect(screen.queryByText(/private detail/)).not.toBeInTheDocument();
  });

  it('displays detail permission failures with their request ID', async () => {
    apiMocks.auditDetail.mockRejectedValue({ status: 403, code: 'FORBIDDEN', requestId: 'detail-request' });
    renderPage('/audit?event=audit-1');
    const dialog = await screen.findByRole('dialog', { name: 'Audit event: audit-1' });
    expect(await within(dialog).findByText('Permission denied. You do not have access to this operation.')).toBeInTheDocument();
    expect(within(dialog).getByText('Request ID: detail-request')).toBeInTheDocument();
  });

  it.each<{
    name: string;
    evidence: OpsAuditEvidence;
    localized: string[];
    raw: string[];
  }>([
    {
      name: 'grant scope and decision',
      evidence: { kind: 'grant', tenant_id: 'tenant-alpha', grant_id: 'grant-1', scope: 'read-only', approval_ref: 'approval-1', decision: 'approved' },
      localized: ['只读', '已批准'],
      raw: ['grant-1', 'approval-1']
    },
    {
      name: 'incident severity',
      evidence: { kind: 'incident', incident_id: 'incident-1', severity: 'SEV2', evidence_refs: ['evidence://incident-1'] },
      localized: ['严重级别 2'],
      raw: ['incident-1', 'evidence://incident-1']
    },
    {
      name: 'observability level',
      evidence: { kind: 'observability', alert_id: 'alert-1', level: 'L2', evidence_ref: 'evidence://alert-1' },
      localized: ['级别 2'],
      raw: ['alert-1', 'evidence://alert-1']
    },
    {
      name: 'mutation outcome',
      evidence: { kind: 'mutation', mutation_id: 'mutation-1', outcome: 'applied', source_audit_id: 'audit-source', source_action: 'tenant.status_changed' },
      localized: ['已应用'],
      raw: ['mutation-1', 'audit-source', 'tenant.status_changed']
    }
  ])('localizes $name while preserving raw evidence identifiers', async ({ evidence, localized, raw }) => {
    await i18n.changeLanguage('zh-CN');
    apiMocks.auditDetail.mockResolvedValue({ ...auditDetail, evidence });
    renderPage('/audit?event=audit-1');

    const dialog = await screen.findByRole('dialog', { name: '审计事件：audit-1' });
    await within(dialog).findByText(localized[0]);
    for (const value of localized) expect(within(dialog).getByText(value)).toBeInTheDocument();
    for (const value of raw) expect(within(dialog).getAllByText(value).length).toBeGreaterThan(0);
    expect(within(dialog).getByText('活跃')).toBeInTheDocument();
    expect(within(dialog).getByText('已暂停')).toBeInTheDocument();
    expect(within(dialog).getByText('Tenant.Suspended')).toBeInTheDocument();
    expect(within(dialog).getAllByText('tenant-alpha').length).toBeGreaterThan(0);
    expect(within(dialog).getByText('a'.repeat(64))).toBeInTheDocument();
  });

  it.each([
    { locale: 'en-US', dialogName: 'Audit event: audit-1', components: 'Postgres full backup, RustFS, and future_component' },
    { locale: 'zh-CN', dialogName: '审计事件：audit-1', components: 'Postgres 全量备份、RustFS和future_component' }
  ])('localizes known backup component tokens in $locale while preserving unknown tokens', async ({ locale, dialogName, components }) => {
    await i18n.changeLanguage(locale);
    apiMocks.auditDetail.mockResolvedValue({
      ...auditDetail,
      evidence: { ...auditDetail.evidence, components: ['postgres', 'rustfs', 'future_component'] }
    });
    renderPage('/audit?event=audit-1');

    const dialog = await screen.findByRole('dialog', { name: dialogName });
    expect(await within(dialog).findByText(components)).toBeInTheDocument();
    expect(within(dialog).getByText('profile-1')).toBeInTheDocument();
    expect(within(dialog).getByText('b'.repeat(64))).toBeInTheDocument();
  });
});

describe('AuditPage export and presentation', () => {
  it('exports only the current page with a snapshot filename and neutralized CSV', async () => {
    apiMocks.audit.mockResolvedValue({
      ...auditPage,
      matched_total: 2,
      items: [{
        ...auditRow,
        id: '=HYPERLINK("https://evil.example")',
        operator_id: '+SUM(1,2)',
        action: '@cmd',
        target: 'target,with,commas',
        request_id: 'line\nbreak'
      }]
    });
    const createObjectURL = vi.fn((blob: Blob) => {
      expect(blob).toBeInstanceOf(Blob);
      return 'blob:audit-export';
    });
    const revokeObjectURL = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: createObjectURL });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revokeObjectURL });
    let downloadedFilename = '';
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      downloadedFilename = this.download;
    });

    renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Export current page (CSV)' })).toBeEnabled());
    expect(screen.getByText('Exports only the current page, not the full filtered result.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Export current page (CSV)' }));

    expect(createObjectURL).toHaveBeenCalledTimes(1);
    const blob = createObjectURL.mock.calls[0][0] as Blob;
    const csv = await blobText(blob);
    expect(csv).toContain('id,created_at,operator_id,action,target,tenant_id,request_id,before_status,after_status,reason_recorded');
    expect(csv).toContain(`'=HYPERLINK(""https://evil.example"")`);
    expect(csv).toContain("'+SUM(1,2)");
    expect(csv).toContain("'@cmd");
    expect(csv).toContain('"target,with,commas"');
    expect(csv).not.toContain('audit-not-on-page');
    expect(downloadedFilename).toBe('ops-audit-current-page-2026-11-25T10-01-00Z.csv');
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:audit-export');
  });

  it('renders mobile cards with full-width 44px detail actions', async () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 390 });
    expect(window.innerWidth).toBe(390);
    renderPage();
    fireEvent(window, new Event('resize'));
    const detail = await screen.findByRole('button', { name: 'View details' });
    expect(detail).toHaveStyle({ minHeight: '44px', width: '100%' });
    expect(await screen.findByTestId('audit-mobile-list')).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('localizes controls and status while preserving raw identifiers', async () => {
    renderPage();
    expect(await screen.findByText('operator-42')).toBeInTheDocument();
    expect(screen.getByText('Tenant.Suspended')).toBeInTheDocument();
    expect(screen.getAllByText('tenant-alpha').length).toBeGreaterThan(0);
    expect(screen.getByText('request-1')).toBeInTheDocument();

    await act(async () => { await i18n.changeLanguage('zh-CN'); });
    expect(screen.getByRole('heading', { level: 1, name: '运营审计' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '导出当前页（CSV）' })).toBeInTheDocument();
    expect(screen.getByText('仅导出当前页，不是完整筛选结果。')).toBeInTheDocument();
    expect(screen.getByText('operator-42')).toBeInTheDocument();
    expect(screen.getByText('Tenant.Suspended')).toBeInTheDocument();
    expect(screen.getAllByText('tenant-alpha').length).toBeGreaterThan(0);
    expect(screen.getByText('request-1')).toBeInTheDocument();
    expect(screen.getByText('活跃 → 已暂停')).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('zh-CN');
  });
});
