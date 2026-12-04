import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { field, findField, renderPage } from '../../test/renderPage';
import { PerformanceActionsPage } from './PerformanceActionsPage';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';

const apiMocks = vi.hoisted(() => ({
  performanceActions: vi.fn(), improvements: vi.fn(), employees: vi.fn(), performAction: vi.fn(),
  proposeImprovement: vi.fn(), appealPerformanceAction: vi.fn(), resolvePerformanceAppeal: vi.fn(), reviewImprovement: vi.fn(),
  localization: vi.fn()
}));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Owner', displayName: 'Owner' });
  apiMocks.performanceActions.mockResolvedValue([]);
  apiMocks.improvements.mockResolvedValue([]);
  apiMocks.employees.mockResolvedValue([{ id: 'employee-1', employeeNo: 'E-1', displayName: 'Engineer' }]);
  apiMocks.performAction.mockResolvedValue({});
  apiMocks.proposeImprovement.mockResolvedValue({});
  apiMocks.appealPerformanceAction.mockResolvedValue({});
  apiMocks.resolvePerformanceAppeal.mockResolvedValue({});
  apiMocks.reviewImprovement.mockResolvedValue({});
  apiMocks.localization.mockResolvedValue({ locale: 'en-US', timeZone: 'UTC', currency: 'USD', version: 1 });
});

async function chooseEmployee(index = 0) {
  fireEvent.mouseDown(screen.getAllByRole('combobox', { name: 'Employee ID' })[index]);
  fireEvent.click(await screen.findByRole('option', { name: 'Engineer · E-1' }));
}

async function prepareTermination() {
  renderPage(<PerformanceActionsPage />);
  await findField('Employee ID');
  fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Action' }));
  fireEvent.click(await screen.findByRole('option', { name: 'Terminate' }));
  await chooseEmployee();
  fireEvent.change(field('Reason'), { target: { value: 'Approved offboarding review completed.' } });
  fireEvent.change(field('Boss approval ID'), { target: { value: 'approval-1' } });
  return screen.getByRole('button', { name: 'Execute action' });
}

async function confirmTermination() {
  const dialog = await screen.findByRole('dialog');
  expect(within(dialog).getByText(/Terminate employee employee-1/)).toBeInTheDocument();
  expect(within(dialog).getByText(/approval approval-1/)).toBeInTheDocument();
  fireEvent.change(within(dialog).getByRole('textbox', { name: 'Type employee-1 to confirm' }), { target: { value: 'employee-1' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Execute action' }));
}

describe('PerformanceActionsPage termination', () => {
  it('keeps action and improvement lists readable while disabling only employee-dependent forms', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Primary action list',
      approvalId: null, status: 'Completed', appealStatus: 'None'
    }]);
    apiMocks.improvements.mockResolvedValue([{
      id: 'improvement-1', employeeId: 'employee-1', category: 'process', summary: 'Primary improvement list',
      expectedBenefit: 'Readable without employee lookup', status: 'Proposed'
    }]);
    renderPage(<PerformanceActionsPage />);

    expect(await screen.findByText('Primary action list')).toBeInTheDocument();
    expect(screen.getByText('Primary improvement list')).toBeInTheDocument();
    expect(screen.getByText('Permission denied: employees.read is required to load employee names. Primary page data remains available.')).toBeInTheDocument();
    for (const employeeSelect of screen.getAllByRole('combobox', { name: 'Employee ID' })) {
      expect(employeeSelect).toBeDisabled();
    }
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Submit proposal' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Appeal' })).toBeDisabled();
    expect(screen.getByText('Proposing or reviewing improvements and creating or resolving performance appeals require tenant.write.')).toBeInTheDocument();
    expect(apiMocks.employees).not.toHaveBeenCalled();
  });

  it('requires approval, reason and explicit employee-identifying confirmation', async () => {
    renderPage(<PerformanceActionsPage />);
    await findField('Employee ID');
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Action' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Terminate' }));
    await chooseEmployee();
    fireEvent.change(field('Reason'), { target: { value: 'Approved offboarding review completed.' } });
    const execute = screen.getByRole('button', { name: 'Execute action' });
    expect(execute).toBeDisabled();
    fireEvent.change(field('Boss approval ID'), { target: { value: 'approval-1' } });
    expect(execute).toBeEnabled();
    fireEvent.click(execute);
    expect(apiMocks.performAction).not.toHaveBeenCalled();
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Terminate employee employee-1/)).toBeInTheDocument();
    expect(within(dialog).getByText(/approval approval-1/)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Execute action' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Type employee-1 to confirm' }), { target: { value: 'employee-1' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Execute action' }));
    await waitFor(() => expect(apiMocks.performAction).toHaveBeenCalledWith('employee-1', 'Terminate', 'Approved offboarding review completed.', 'approval-1'));
  });

  it('renders termination errors, retains approval context and prevents duplicate retries', async () => {
    let complete!: (value: unknown) => void;
    apiMocks.performAction.mockRejectedValueOnce(new Error('Termination conflict')).mockReturnValueOnce(new Promise(resolve => { complete = resolve; }));
    const execute = await prepareTermination();

    fireEvent.click(execute);
    await confirmTermination();
    expect(await screen.findByText('Termination conflict')).toBeInTheDocument();
    expect(field('Boss approval ID')).toHaveValue('approval-1');
    expect(field('Reason')).toHaveValue('Approved offboarding review completed.');
    fireEvent.click(execute);
    await confirmTermination();
    await waitFor(() => expect(apiMocks.performAction).toHaveBeenCalledTimes(2));
    expect(execute).toBeDisabled();
    fireEvent.click(execute);
    expect(apiMocks.performAction).toHaveBeenCalledTimes(2);
    await act(async () => complete({}));
    expect(await screen.findByText('Performance action recorded.')).toBeInTheDocument();
  });

  it('denies action, improvement, and appeal writes to a member without approval or tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read'] });
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Readable action',
      approvalId: null, status: 'Completed', appealStatus: 'None'
    }]);
    apiMocks.improvements.mockResolvedValue([{
      id: 'improvement-1', employeeId: 'employee-1', category: 'process', summary: 'Readable improvement',
      expectedBenefit: 'Readable benefit', status: 'Proposed'
    }]);
    renderPage(<PerformanceActionsPage />);

    expect(await screen.findByText('Readable action')).toBeInTheDocument();
    expect(screen.getByText('Readable improvement')).toBeInTheDocument();
    expect(screen.getByText('Performing employment actions requires Owner, Co-owner, or matching approval authority; termination also requires approval.employee.terminate.')).toBeInTheDocument();
    expect(screen.getByText('Proposing or reviewing improvements and creating or resolving performance appeals require tenant.write.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Submit proposal' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Appeal' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Approve' })).toBeDisabled();
    expect(apiMocks.performAction).not.toHaveBeenCalled();
    expect(apiMocks.proposeImprovement).not.toHaveBeenCalled();
    expect(apiMocks.appealPerformanceAction).not.toHaveBeenCalled();
    expect(apiMocks.reviewImprovement).not.toHaveBeenCalled();
  });

  it('allows generic approval authority for non-termination actions but not termination or improvements', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'approval.employee.coaching'] });
    renderPage(<PerformanceActionsPage />);
    await findField('Employee ID');
    await chooseEmployee();
    fireEvent.change(field('Reason'), { target: { value: 'Coaching plan approved with evidence.' } });
    const execute = screen.getByRole('button', { name: 'Execute action' });
    expect(execute).toBeEnabled();
    fireEvent.click(execute);
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Type employee-1 to confirm' }), { target: { value: 'employee-1' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Execute action' }));
    await waitFor(() => expect(apiMocks.performAction).toHaveBeenCalledWith('employee-1', 'Coaching', 'Coaching plan approved with evidence.', undefined));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Action' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Terminate' }));
    fireEvent.change(field('Reason'), { target: { value: 'Termination requires exact authority.' } });
    fireEvent.change(field('Boss approval ID'), { target: { value: 'approval-1' } });
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Submit proposal' })).toBeDisabled();
  });

  it('allows the exact terminate capability to terminate without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'approval.employee.terminate'] });
    const execute = await prepareTermination();
    expect(execute).toBeEnabled();
    fireEvent.click(execute);
    await confirmTermination();
    await waitFor(() => expect(apiMocks.performAction).toHaveBeenCalledWith('employee-1', 'Terminate', 'Approved offboarding review completed.', 'approval-1'));
  });

  it('allows tenant.write to propose and review improvements and create appeals but not perform actions', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'tenant.write'] });
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Appealable action',
      approvalId: null, status: 'Completed', appealStatus: 'None'
    }]);
    apiMocks.improvements.mockResolvedValue([{
      id: 'improvement-1', employeeId: 'employee-1', category: 'process', summary: 'Proposed improvement',
      expectedBenefit: 'Expected benefit', status: 'Proposed'
    }]);
    renderPage(<PerformanceActionsPage />);
    await findField('Employee ID');

    await chooseEmployee(1);
    fireEvent.change(field('Summary'), { target: { value: 'Improve the review checklist.' } });
    fireEvent.change(field('Expected benefit'), { target: { value: 'Fewer missed review steps.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Submit proposal' }));
    await waitFor(() => expect(apiMocks.proposeImprovement).toHaveBeenCalledWith('employee-1', 'process', 'Improve the review checklist.', 'Fewer missed review steps.'));

    fireEvent.click(screen.getByRole('button', { name: 'Approve' }));
    const reviewDialog = await screen.findByRole('dialog');
    fireEvent.change(within(reviewDialog).getByRole('textbox', { name: 'Reason' }), { target: { value: 'Independent review confirmed the improvement evidence.' } });
    fireEvent.click(within(reviewDialog).getByRole('button', { name: 'Approve' }));
    await waitFor(() => expect(apiMocks.reviewImprovement).toHaveBeenCalledWith('improvement-1', true, 'Member', 'Independent review confirmed the improvement evidence.'));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    fireEvent.click(screen.getByRole('button', { name: 'Appeal' }));
    const appealDialog = await screen.findByRole('dialog');
    fireEvent.change(within(appealDialog).getByRole('textbox', { name: 'Reason' }), { target: { value: 'The action outcome needs independent review.' } });
    fireEvent.click(within(appealDialog).getByRole('button', { name: 'Appeal' }));
    await waitFor(() => expect(apiMocks.appealPerformanceAction).toHaveBeenCalledWith('action-1', 'The action outcome needs independent review.'));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeDisabled();
    expect(apiMocks.performAction).not.toHaveBeenCalled();
  });

  it('allows tenant.write to resolve an open performance appeal', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Open appeal',
      approvalId: null, status: 'Completed', appealStatus: 'Open'
    }]);
    renderPage(<PerformanceActionsPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Uphold' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Appeal resolution' }), { target: { value: 'Upheld after reviewing the original evidence.' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Resolve appeal' }));
    await waitFor(() => expect(apiMocks.resolvePerformanceAppeal).toHaveBeenCalledWith('action-1', true, 'Member', 'Upheld after reviewing the original evidence.'));
  });

  it('allows an Owner to use action, improvement, and appeal controls', async () => {
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Owner action',
      approvalId: null, status: 'Completed', appealStatus: 'None'
    }]);
    apiMocks.improvements.mockResolvedValue([{
      id: 'improvement-1', employeeId: 'employee-1', category: 'process', summary: 'Owner improvement',
      expectedBenefit: 'Owner benefit', status: 'Proposed'
    }]);
    renderPage(<PerformanceActionsPage />);
    await findField('Employee ID');
    await chooseEmployee();
    fireEvent.change(field('Reason'), { target: { value: 'Owner approved coaching plan.' } });
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Appeal' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Approve' })).toBeEnabled();
    await chooseEmployee(1);
    fireEvent.change(field('Summary'), { target: { value: 'Owner improvement proposal.' } });
    fireEvent.change(field('Expected benefit'), { target: { value: 'Owner expected benefit.' } });
    expect(screen.getByRole('button', { name: 'Submit proposal' })).toBeEnabled();
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'tenant.write', ''] })]
  ])('denies every performance write for a %s session', async (_label, session) => {
    authMocks.session = session;
    apiMocks.performanceActions.mockResolvedValue([{
      id: 'action-1', employeeId: 'employee-1', actionType: 'Coaching', reason: 'Readable action',
      approvalId: null, status: 'Completed', appealStatus: 'None'
    }]);
    apiMocks.improvements.mockResolvedValue([{
      id: 'improvement-1', employeeId: 'employee-1', category: 'process', summary: 'Readable improvement',
      expectedBenefit: 'Readable benefit', status: 'Proposed'
    }]);
    renderPage(<PerformanceActionsPage />);
    expect(await screen.findByText('Readable action')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Execute action' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Submit proposal' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Appeal' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Approve' })).toBeDisabled();
    expect(apiMocks.performAction).not.toHaveBeenCalled();
    expect(apiMocks.proposeImprovement).not.toHaveBeenCalled();
    expect(apiMocks.appealPerformanceAction).not.toHaveBeenCalled();
    expect(apiMocks.reviewImprovement).not.toHaveBeenCalled();
  });
});
