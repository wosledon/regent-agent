import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { field, renderPage } from '../../test/renderPage';
import { AgentGovernancePage } from './AgentGovernancePage';
import { makeSessionSummary } from '../../test/authSession';
import type { SessionSummary } from '../../app/AuthContext';

const apiMocks = vi.hoisted(() => ({
  taskGovernance: vi.fn(), agentEvolution: vi.fn(), assessCapability: vi.fn(), createReviewTask: vi.fn(),
  approveReviewTask: vi.fn(), createDebate: vi.fn(), discloseTools: vi.fn(), setToolPolicy: vi.fn(), localization: vi.fn(),
  registerTaskType: vi.fn(), createPrompt: vi.fn(), activatePrompt: vi.fn(), activateSkill: vi.fn(),
  publishAgentAsset: vi.fn(), createOnboardingBaseline: vi.fn(), reassignTask: vi.fn()
}));
const authMocks = vi.hoisted(() => ({
  session: {
    email: 'owner@example.test', displayName: 'Owner', tenantId: '11111111-1111-1111-1111-111111111111',
    role: 'Owner', authMethod: 'Oidc', sessionKind: 'Standard', restricted: false, allowedActions: [], capabilities: ['dashboard.read'],
    effectiveAccess: { canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' }
  } as SessionSummary
}));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = {
    email: 'owner@example.test', displayName: 'Owner', tenantId: '11111111-1111-1111-1111-111111111111',
    role: 'Owner', authMethod: 'Oidc', sessionKind: 'Standard', restricted: false, allowedActions: [], capabilities: ['dashboard.read'],
    effectiveAccess: { canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' }
  };
  apiMocks.taskGovernance.mockResolvedValue({
    capabilities: [], reviews: [{ id: 'review-1', subjectId: 'subject-1', status: 'Open' }], debates: [], ledger: []
  });
  apiMocks.agentEvolution.mockResolvedValue({ prompts: [], skills: [], onboardingBaselines: [], publicAssets: [], toolPolicies: [] });
  apiMocks.assessCapability.mockResolvedValue({});
  apiMocks.createReviewTask.mockResolvedValue({});
  apiMocks.approveReviewTask.mockResolvedValue({});
  apiMocks.createDebate.mockResolvedValue({});
  apiMocks.discloseTools.mockResolvedValue({ tools: [{ name: 'research.search', level: 'Primary' }] });
  apiMocks.setToolPolicy.mockResolvedValue({});
  apiMocks.registerTaskType.mockResolvedValue({});
  apiMocks.createPrompt.mockResolvedValue({});
  apiMocks.activatePrompt.mockResolvedValue({});
  apiMocks.activateSkill.mockResolvedValue({});
  apiMocks.publishAgentAsset.mockResolvedValue({});
  apiMocks.createOnboardingBaseline.mockResolvedValue({});
  apiMocks.reassignTask.mockResolvedValue({});
  apiMocks.localization.mockResolvedValue({ locale: 'en-US', timeZone: 'UTC', currency: 'USD', version: 1 });
});

function openView(label: string) {
  fireEvent.click(screen.getByRole('button', { name: label }));
}

describe('AgentGovernancePage authoritative inputs', () => {
  it('shows read-only caller authority separately from policy requirements', async () => {
    renderPage(<AgentGovernancePage />);
    expect(await screen.findByText('Caller authority (read-only)')).toBeInTheDocument();
    expect(screen.getByText('Role: Owner · Authentication: OIDC · Session: Standard')).toBeInTheDocument();
    expect(screen.getByText('dashboard.read')).toBeInTheDocument();
    expect(field('Policy-required capabilities')).toHaveValue('research.execute');
  });

  it('keeps tool policy saves on tenant.write while restricted activation needs its exact capability', async () => {
    authMocks.session = { ...authMocks.session, role: 'Member', capabilities: ['tenant.write'] };
    renderPage(<AgentGovernancePage />);

    fireEvent.click(await screen.findByRole('button', { name: 'Disclose' }));
    await waitFor(() => expect(apiMocks.discloseTools).toHaveBeenCalledWith(['tenant.write'], false));
    fireEvent.click(screen.getByRole('button', { name: 'Save policy' }));
    await waitFor(() => expect(apiMocks.setToolPolicy).toHaveBeenCalledOnce());
  });

  it.each<[string, boolean]>([
    ['tools.restricted.activate', true],
    ['TOOLS.RESTRICTED.ACTIVATE', true],
    [' tools.restricted.activate ', false]
  ])('derives restricted activation from raw capability %s', async (capability, expected) => {
    authMocks.session = { ...authMocks.session, role: 'Member', capabilities: [capability] };
    renderPage(<AgentGovernancePage />);

    expect(await screen.findByRole('button', { name: 'Save policy' })).toBeDisabled();
    expect(screen.getAllByText(expected ? 'active' : 'not active').length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole('button', { name: 'Disclose' }));
    await waitFor(() => expect(apiMocks.discloseTools).toHaveBeenCalledWith([capability], expected));
  });

  it('collects real capability scores instead of writing fixed demo values', async () => {
    renderPage(<AgentGovernancePage />);
    await screen.findByRole('button', { name: 'Task type and capability' });
    openView('Task type and capability');
    const assess = await screen.findByRole('button', { name: 'Assess capability' });
    expect(assess).toBeDisabled();
    fireEvent.change(field('Employee ID'), { target: { value: 'employee-1' } });
    for (const [label, value] of [['Model score (0–1)', '0.7'], ['History score (0–1)', '0.6'], ['Tool fit (0–1)', '0.8'], ['Context fit (0–1)', '0.9'], ['Confidence (0–1)', '0.75']]) {
      fireEvent.change(field(label), { target: { value } });
    }
    fireEvent.click(assess);
    await waitFor(() => expect(apiMocks.assessCapability).toHaveBeenCalledWith({
      employeeId: 'employee-1', dimension: 'engineering', modelScore: 0.7, historyScore: 0.6,
      toolFit: 0.8, contextFit: 0.9, confidence: 0.75
    }));
  });

  it('requires real review identities and a user-selected debate deadline', async () => {
    renderPage(<AgentGovernancePage />);
    await screen.findByRole('button', { name: 'Create review' });
    fireEvent.change(field('Review author'), { target: { value: '' } });
    fireEvent.change(field('Review subject ID'), { target: { value: 'subject-2' } });
    expect(screen.getByRole('button', { name: 'Create review' })).toBeDisabled();
    fireEvent.change(field('Review author'), { target: { value: 'reviewer@example.test' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create review' }));
    await waitFor(() => expect(apiMocks.createReviewTask).toHaveBeenCalledWith(expect.objectContaining({ author: 'reviewer@example.test' })));

    fireEvent.change(field('Review approver'), { target: { value: 'approver@example.test' } });
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }));
    const approvalDialog = await screen.findByRole('dialog');
    fireEvent.change(within(approvalDialog).getByRole('textbox', { name: 'Type subject-1 to confirm' }), { target: { value: 'subject-1' } });
    fireEvent.click(within(approvalDialog).getByRole('button', { name: 'Approve' }));
    await waitFor(() => expect(apiMocks.approveReviewTask).toHaveBeenCalledWith('review-1', 'approver@example.test'));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    fireEvent.change(field('Debate question'), { target: { value: 'Should this release proceed?' } });
    expect(screen.getByRole('button', { name: 'Open debate' })).toBeDisabled();
    fireEvent.change(field('Debate deadline'), { target: { value: '2099-01-01T12:00' } });
    fireEvent.click(screen.getByRole('button', { name: 'Open debate' }));
    await waitFor(() => expect(apiMocks.createDebate).toHaveBeenCalledWith(expect.objectContaining({ deadline: new Date('2099-01-01T12:00').toISOString() })));
  });

  it('does not attach a late disclosure result to changed policy inputs', async () => {
    let complete!: (value: { tools: { name: string; level: string }[] }) => void;
    apiMocks.discloseTools.mockReturnValue(new Promise(resolve => { complete = resolve; }));
    renderPage(<AgentGovernancePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Disclose' }));
    await waitFor(() => expect(apiMocks.discloseTools).toHaveBeenCalledOnce());
    fireEvent.change(field('Policy-required capabilities'), { target: { value: 'research.execute,audit.read' } });
    await act(async () => complete({ tools: [{ name: 'research.search', level: 'Primary' }] }));

    expect(screen.queryByText('Primary: research.search')).not.toBeInTheDocument();
    expect(screen.queryByText('Tool disclosure evaluated.')).not.toBeInTheDocument();
  });

  it('clears stale disclosure output when policy inputs change', async () => {
    renderPage(<AgentGovernancePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Disclose' }));
    expect(await screen.findByText('Primary: research.search')).toBeInTheDocument();
    fireEvent.change(field('Policy-required capabilities'), { target: { value: 'research.execute,audit.read' } });
    expect(screen.queryByText('Primary: research.search')).not.toBeInTheDocument();
  });

  it('does not attach a late disclosure error to changed policy inputs', async () => {
    let fail!: (reason: unknown) => void;
    apiMocks.discloseTools.mockReturnValue(new Promise((_resolve, reject) => { fail = reject; }));
    renderPage(<AgentGovernancePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Disclose' }));
    await waitFor(() => expect(apiMocks.discloseTools).toHaveBeenCalledOnce());
    fireEvent.change(field('Policy-required capabilities'), { target: { value: 'research.execute,audit.read' } });
    await act(async () => { fail(new Error('Stale disclosure failed')); });

    expect(screen.queryByText('Stale disclosure failed')).not.toBeInTheDocument();
  });

  it('does not revive a disclosure error after policy inputs change away and back', async () => {
    apiMocks.discloseTools.mockRejectedValue(new Error('Disclosure conflict'));
    renderPage(<AgentGovernancePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Disclose' }));
    expect(await screen.findByText('Disclosure conflict')).toBeInTheDocument();

    const capabilities = field('Policy-required capabilities');
    fireEvent.change(capabilities, { target: { value: 'research.execute,audit.read' } });
    expect(screen.queryByText('Disclosure conflict')).not.toBeInTheDocument();
    fireEvent.change(capabilities, { target: { value: 'research.execute' } });
    expect(screen.queryByText('Disclosure conflict')).not.toBeInTheDocument();
  });

  it('lets a valid member disclose tools while disabling every governance write', async () => {
    authMocks.session = { ...authMocks.session, role: 'Member', capabilities: [] };
    apiMocks.agentEvolution.mockResolvedValue({
      prompts: [
        { id: 'prompt-draft', name: 'Draft prompt', version: 1, kind: 'Operations', status: 'Draft' },
        { id: 'prompt-active', name: 'Active prompt', version: 2, kind: 'Operations', status: 'Active' }
      ],
      skills: [
        { id: 'skill-draft', name: 'Draft skill', version: 1, status: 'Draft' },
        { id: 'skill-active', name: 'Active skill', version: 2, status: 'Active' }
      ],
      onboardingBaselines: [], publicAssets: [], toolPolicies: []
    });
    renderPage(<AgentGovernancePage />);

    expect(await screen.findByText('Changes to task types, capability assessments, prompts, skills, onboarding baselines, tool policies, reviews, debates, and task reassignments require tenant.write. Tool disclosure remains available to valid members.')).toBeInTheDocument();
    for (const name of ['Save policy', 'Create review', 'Approve', 'Open debate']) {
      expect(screen.getByRole('button', { name })).toBeDisabled();
    }
    openView('Task type and capability');
    for (const name of ['Register task type', 'Assess capability', 'Create version']) {
      expect(screen.getByRole('button', { name })).toBeDisabled();
    }
    for (const button of [...screen.getAllByRole('button', { name: 'Activate' }), ...screen.getAllByRole('button', { name: 'Publish' })]) {
      expect(button).toBeDisabled();
    }
    openView('Assets & baselines');
    expect(screen.getByRole('button', { name: 'Create onboarding baseline' })).toBeDisabled();
    openView('Work ledger');
    expect(screen.getByRole('button', { name: 'Reassign with approval' })).toBeDisabled();
    openView('Governance controls');
    const disclose = screen.getByRole('button', { name: 'Disclose' });
    expect(disclose).toBeEnabled();
    fireEvent.click(disclose);
    await waitFor(() => expect(apiMocks.discloseTools).toHaveBeenCalledWith([], false));
    expect(apiMocks.registerTaskType).not.toHaveBeenCalled();
    expect(apiMocks.assessCapability).not.toHaveBeenCalled();
    expect(apiMocks.createPrompt).not.toHaveBeenCalled();
    expect(apiMocks.activatePrompt).not.toHaveBeenCalled();
    expect(apiMocks.activateSkill).not.toHaveBeenCalled();
    expect(apiMocks.publishAgentAsset).not.toHaveBeenCalled();
    expect(apiMocks.createOnboardingBaseline).not.toHaveBeenCalled();
    expect(apiMocks.setToolPolicy).not.toHaveBeenCalled();
    expect(apiMocks.createReviewTask).not.toHaveBeenCalled();
    expect(apiMocks.approveReviewTask).not.toHaveBeenCalled();
    expect(apiMocks.createDebate).not.toHaveBeenCalled();
    expect(apiMocks.reassignTask).not.toHaveBeenCalled();
  });

  it('lets tenant.write register task types and save tool policies', async () => {
    authMocks.session = { ...authMocks.session, role: 'Member', capabilities: ['tenant.write'] };
    renderPage(<AgentGovernancePage />);

    expect(await screen.findByRole('button', { name: 'Save policy' })).toBeEnabled();
    expect(screen.queryByText('Changes to task types, capability assessments, prompts, skills, onboarding baselines, tool policies, reviews, debates, and task reassignments require tenant.write. Tool disclosure remains available to valid members.')).not.toBeInTheDocument();
    openView('Task type and capability');
    expect(screen.getByRole('button', { name: 'Register task type' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Register task type' }));
    await waitFor(() => expect(apiMocks.registerTaskType).toHaveBeenCalledWith(expect.objectContaining({ taskType: 'engineering.implement' })));
    openView('Governance controls');
    fireEvent.click(screen.getByRole('button', { name: 'Save policy' }));
    await waitFor(() => expect(apiMocks.setToolPolicy).toHaveBeenCalledOnce());
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('denies governance writes and disclosure for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderPage(<AgentGovernancePage />);

    expect(await screen.findByRole('button', { name: 'Save policy' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Disclose' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Disclose' }));
    openView('Task type and capability');
    expect(screen.getByRole('button', { name: 'Register task type' })).toBeDisabled();
    expect(apiMocks.discloseTools).not.toHaveBeenCalled();
    expect(apiMocks.registerTaskType).not.toHaveBeenCalled();
    expect(apiMocks.setToolPolicy).not.toHaveBeenCalled();
  });

  it('shows restricted activation for Owner even without an explicit capability', async () => {
    renderPage(<AgentGovernancePage />);
    expect(await screen.findByRole('button', { name: 'Save policy' })).toBeEnabled();
    expect(screen.getAllByText('active').length).toBeGreaterThan(0);
  });
});
