import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { field, renderPage } from '../../test/renderPage';
import { WorkflowsPage } from './WorkflowsPage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({
  workflows: vi.fn(), createWorkflow: vi.fn(), nominateWorkflow: vi.fn(), reviewWorkflow: vi.fn(),
  startWorkflow: vi.fn(), advanceWorkflow: vi.fn()
}));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));

const workflows = [
  { id: 'workflow-personal', name: 'Personal workflow', version: 1, steps: ['Draft'], status: 'Personal', scopePositionId: 'position-1' },
  { id: 'workflow-nominated', name: 'Nominated workflow', version: 2, steps: ['Review'], status: 'Nominated', scopePositionId: 'position-1' },
  { id: 'workflow-active', name: 'Active workflow', version: 3, steps: ['Run'], status: 'Active', scopePositionId: 'position-1' }
];
const run = { id: 'run-1', workflowId: 'workflow-active', currentStep: 0, status: 'Running' };

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
  apiMocks.workflows.mockResolvedValue(workflows);
  apiMocks.createWorkflow.mockResolvedValue(workflows[0]);
  apiMocks.nominateWorkflow.mockResolvedValue(workflows[0]);
  apiMocks.reviewWorkflow.mockResolvedValue(workflows[1]);
  apiMocks.startWorkflow.mockResolvedValue(run);
  apiMocks.advanceWorkflow.mockResolvedValue({ ...run, currentStep: 1 });
});

describe('WorkflowsPage write permissions', () => {
  it('lets a member without tenant.write start and advance runs but not capture, nominate or review', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    renderPage(<WorkflowsPage />);

    expect(await screen.findByText(/Personal workflow/)).toBeInTheDocument();
    expect(screen.getByText('Capturing, nominating, and reviewing workflows requires tenant.write. Valid members can still start and advance approved runs.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Capture workflow' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Nominate' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Review' })).toBeDisabled();
    expect(field('Name')).toBeDisabled();

    const start = screen.getByRole('button', { name: 'Start run' });
    expect(start).toBeEnabled();
    fireEvent.click(start);
    await waitFor(() => expect(apiMocks.startWorkflow).toHaveBeenCalledWith('workflow-active'));

    const advance = await screen.findByRole('button', { name: 'Advance' });
    expect(advance).toBeEnabled();
    fireEvent.click(advance);
    await waitFor(() => expect(apiMocks.advanceWorkflow).toHaveBeenCalledWith('run-1'));
    expect(screen.getByRole('group', { name: 'Workflow canvas' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: '1. Run. Completed' }));
    expect(screen.getAllByText('1. Run').length).toBeGreaterThan(0);
    expect(apiMocks.createWorkflow).not.toHaveBeenCalled();
    expect(apiMocks.nominateWorkflow).not.toHaveBeenCalled();
    expect(apiMocks.reviewWorkflow).not.toHaveBeenCalled();
  });

  it('allows a member with tenant.write to capture, nominate and review workflows', async () => {
    renderPage(<WorkflowsPage />);
    await screen.findByText(/Personal workflow/);

    fireEvent.change(field('Name'), { target: { value: 'Release checklist' } });
    fireEvent.change(field('Steps (one per line)'), { target: { value: 'Verify\nApprove' } });
    fireEvent.change(field('Scope position ID'), { target: { value: 'position-1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Capture workflow' }));
    await waitFor(() => expect(apiMocks.createWorkflow).toHaveBeenCalledWith('Release checklist', ['Verify', 'Approve'], 'position-1'));

    fireEvent.click(screen.getByRole('button', { name: 'Nominate' }));
    await waitFor(() => expect(apiMocks.nominateWorkflow).toHaveBeenCalledWith('workflow-personal'));

    fireEvent.click(screen.getByRole('button', { name: 'Review' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Review note' }), { target: { value: 'Independent review confirmed the workflow steps and ownership.' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Review' }));
    await waitFor(() => expect(apiMocks.reviewWorkflow).toHaveBeenCalledWith('workflow-nominated', 'Adopt', 'Member', 'Independent review confirmed the workflow steps and ownership.'));
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('never runs or mutates workflows for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderPage(<WorkflowsPage />);

    expect(await screen.findByText(/Personal workflow/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Capture workflow' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Nominate' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Review' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Start run' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Start run' }));
    expect(apiMocks.startWorkflow).not.toHaveBeenCalled();
    expect(apiMocks.createWorkflow).not.toHaveBeenCalled();
  });
});
