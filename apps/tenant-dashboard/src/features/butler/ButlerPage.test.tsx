import { fireEvent, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { renderPage } from '../../test/renderPage';
import { ButlerPage } from './ButlerPage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({
  butlerReports: vi.fn(), butlerSchedules: vi.fn(), butlerAsk: vi.fn(), generateButlerReport: vi.fn(),
  retryButlerReport: vi.fn(), saveButlerSchedule: vi.fn()
}));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['reports.read', 'tenant.write'] });
  apiMocks.butlerReports.mockResolvedValue([
    { id: 'report-1', title: 'Daily report', kind: 'Daily', summary: 'Summary', status: 'Failed', evidenceRefs: [], createdAt: '2026-11-01T00:00:00Z' }
  ]);
  apiMocks.butlerSchedules.mockResolvedValue([
    { id: 'schedule-1', kind: 'Daily', frequency: 'Daily', enabled: true, nextRunAt: null }
  ]);
  apiMocks.butlerAsk.mockResolvedValue({ intent: 'summary', answer: 'Company summary', evidenceRefs: [] });
  apiMocks.generateButlerReport.mockResolvedValue({});
  apiMocks.retryButlerReport.mockResolvedValue({});
  apiMocks.saveButlerSchedule.mockResolvedValue({});
});

describe('ButlerPage write permissions', () => {
  it('keeps ask and report data available to a member without tenant.write while disabling report management', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['reports.read'] });
    renderPage(<ButlerPage />);

    expect(await screen.findByText('Daily report')).toBeInTheDocument();
    expect(screen.getByText(/Your current role can view this data but does not have permission to make changes/)).toBeInTheDocument();
    const ask = screen.getByRole('button', { name: 'Ask' });
    expect(ask).toBeEnabled();
    fireEvent.click(ask);
    await waitFor(() => expect(apiMocks.butlerAsk).toHaveBeenCalledOnce());

    expect(screen.getByRole('button', { name: 'Enable' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Disable' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Generate now' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeDisabled();
    expect(screen.getByRole('combobox', { name: 'Report kind' })).toHaveAttribute('aria-disabled', 'true');
    fireEvent.click(screen.getByRole('button', { name: 'Generate now' }));
    expect(apiMocks.generateButlerReport).not.toHaveBeenCalled();
    expect(apiMocks.retryButlerReport).not.toHaveBeenCalled();
  });

  it('allows a member with tenant.write to manage schedules and reports', async () => {
    renderPage(<ButlerPage />);
    await screen.findByText('Daily report');

    fireEvent.click(screen.getByRole('button', { name: 'Enable' }));
    await waitFor(() => expect(apiMocks.saveButlerSchedule).toHaveBeenCalledWith('Daily', 'Daily', true));
    fireEvent.click(screen.getByRole('button', { name: 'Generate now' }));
    await waitFor(() => expect(apiMocks.generateButlerReport).toHaveBeenCalledWith('Daily'));
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(apiMocks.retryButlerReport).toHaveBeenCalledWith('report-1'));
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['reports.read', 'tenant.write', ''] })]
  ])('never asks or mutates reports for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderPage(<ButlerPage />);

    expect(await screen.findByRole('button', { name: 'Ask' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Enable' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Generate now' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Ask' }));
    fireEvent.click(screen.getByRole('button', { name: 'Generate now' }));
    expect(apiMocks.butlerAsk).not.toHaveBeenCalled();
    expect(apiMocks.generateButlerReport).not.toHaveBeenCalled();
  });
});
