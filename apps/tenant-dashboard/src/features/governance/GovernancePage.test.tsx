import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { field, renderPage } from '../../test/renderPage';
import { GovernancePage } from './GovernancePage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({
  governance: vi.fn(), containIncident: vi.fn(), recoverIncident: vi.fn(), closeIncident: vi.fn(), verifyIncidentEvidence: vi.fn()
}));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
  apiMocks.governance.mockResolvedValue({
    incidents: [{ id: 'incident-1', title: 'Credential exposure', severity: 'SEV2', status: 'Open' }],
    tools: [], approvalDelegations: [], contentFindings: []
  });
  apiMocks.containIncident.mockResolvedValue({});
  apiMocks.recoverIncident.mockResolvedValue({});
  apiMocks.closeIncident.mockResolvedValue({});
  apiMocks.verifyIncidentEvidence.mockResolvedValue({ valid: true });
});

async function selectIncident(label: string) {
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'Incident response' }));
  fireEvent.click(await screen.findByRole('option', { name: label }));
}

async function confirmAction(name: string) {
  const dialog = await screen.findByRole('dialog');
  fireEvent.click(within(dialog).getByRole('button', { name }));
}

describe('GovernancePage write permissions', () => {
  it('keeps governance data and evidence verification readable for a member without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    renderPage(<GovernancePage />);

    expect(await screen.findByText('Credential exposure')).toBeInTheDocument();
    expect(screen.getByText(/Your current role can view this data but does not have permission to make changes/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record containment' })).toBeDisabled();
    expect(field('Containment action')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Tool supply chain' }));
    expect(screen.getByRole('button', { name: 'Register immutable tool' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Content safety' }));
    expect(screen.getByRole('button', { name: 'Sign evidence' })).toBeDisabled();

    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Incident' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Credential exposure' }));
    const verify = screen.getByRole('button', { name: 'Verify evidence' });
    expect(verify).toBeEnabled();
    fireEvent.click(verify);
    await waitFor(() => expect(apiMocks.verifyIncidentEvidence).toHaveBeenCalledWith('incident-1'));
    expect(apiMocks.containIncident).not.toHaveBeenCalled();
  });

  it('allows a member with tenant.write to record containment', async () => {
    renderPage(<GovernancePage />);
    await selectIncident('Credential exposure · Open');
    fireEvent.change(field('Containment action'), { target: { value: 'Revoked the exposed token family.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record containment' }));
    await confirmAction('Record containment');

    await waitFor(() => expect(apiMocks.containIncident).toHaveBeenCalledWith('incident-1', 'Revoked the exposed token family.'));
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('never mutates governance data for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderPage(<GovernancePage />);

    expect(await screen.findByText('Credential exposure')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record containment' })).toBeDisabled();
    expect(field('Containment action')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Record containment' }));
    expect(apiMocks.containIncident).not.toHaveBeenCalled();
  });
});

describe('GovernancePage incident response', () => {
  it('records only user-entered containment content', async () => {
    renderPage(<GovernancePage />);
    await selectIncident('Credential exposure · Open');
    const contain = screen.getByRole('button', { name: 'Record containment' });
    expect(contain).toBeDisabled();
    fireEvent.change(field('Containment action'), { target: { value: '   ' } });
    expect(contain).toBeDisabled();
    fireEvent.click(contain);
    expect(apiMocks.containIncident).not.toHaveBeenCalled();
    fireEvent.change(field('Containment action'), { target: { value: 'Revoked token family abc and isolated runner-2.' } });
    fireEvent.click(contain);
    expect(apiMocks.containIncident).not.toHaveBeenCalled();
    await confirmAction('Record containment');
    await waitFor(() => expect(apiMocks.containIncident).toHaveBeenCalledWith('incident-1', 'Revoked token family abc and isolated runner-2.'));
  });

  it('renders containment errors and keeps the entered content available for retry', async () => {
    apiMocks.containIncident.mockRejectedValue(new Error('Containment conflict'));
    renderPage(<GovernancePage />);
    await selectIncident('Credential exposure · Open');
    fireEvent.change(field('Containment action'), { target: { value: 'Revoked token family abc and isolated runner-2.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record containment' }));
    await confirmAction('Record containment');
    expect(await screen.findByText('Containment conflict')).toBeInTheDocument();
    expect(field('Containment action')).toHaveValue('Revoked token family abc and isolated runner-2.');
    expect(screen.getByRole('button', { name: 'Record containment' })).toBeEnabled();
  });

  it('requires actual recovery and retrospective summaries', async () => {
    apiMocks.governance.mockResolvedValue({
      incidents: [{ id: 'incident-1', title: 'Credential exposure', severity: 'SEV2', status: 'Contained' }],
      tools: [], approvalDelegations: [], contentFindings: []
    });
    const first = renderPage(<GovernancePage />);
    await selectIncident('Credential exposure · Contained');
    expect(screen.getByRole('button', { name: 'Record recovery' })).toBeDisabled();
    fireEvent.change(field('Recovery summary'), { target: { value: '   ' } });
    expect(screen.getByRole('button', { name: 'Record recovery' })).toBeDisabled();
    fireEvent.change(field('Recovery summary'), { target: { value: 'Rotated credentials and verified clean login traces.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record recovery' }));
    await confirmAction('Record recovery');
    await waitFor(() => expect(apiMocks.recoverIncident).toHaveBeenCalledWith('incident-1', 'Rotated credentials and verified clean login traces.'));
    first.unmount();

    apiMocks.governance.mockResolvedValue({
      incidents: [{ id: 'incident-1', title: 'Credential exposure', severity: 'SEV2', status: 'Recovered' }],
      tools: [], approvalDelegations: [], contentFindings: []
    });
    renderPage(<GovernancePage />);
    await selectIncident('Credential exposure · Recovered');
    expect(screen.getByRole('button', { name: 'Close with retrospective' })).toBeDisabled();
    fireEvent.change(field('Retrospective'), { target: { value: '   ' } });
    expect(screen.getByRole('button', { name: 'Close with retrospective' })).toBeDisabled();
    fireEvent.change(field('Retrospective'), { target: { value: 'Root cause was an over-scoped token; follow-up owner and due date recorded.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Close with retrospective' }));
    const closeDialog = await screen.findByRole('dialog');
    fireEvent.change(within(closeDialog).getByRole('textbox', { name: 'Type Credential exposure to confirm' }), { target: { value: 'Credential exposure' } });
    fireEvent.click(within(closeDialog).getByRole('button', { name: 'Close with retrospective' }));
    await waitFor(() => expect(apiMocks.closeIncident).toHaveBeenCalledWith('incident-1', expect.stringContaining('over-scoped token')));
  });
});
