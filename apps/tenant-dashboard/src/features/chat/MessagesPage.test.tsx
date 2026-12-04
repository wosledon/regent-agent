import { screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderPage } from '../../test/renderPage';
import { MessagesPage } from './MessagesPage';

const apiMocks = vi.hoisted(() => ({ conversations: vi.fn(), employees: vi.fn(), messages: vi.fn() }));
const authMocks = vi.hoisted(() => ({
  session: {
    email: 'member@example.test', displayName: 'Member', tenantId: '11111111-1111-1111-1111-111111111111',
    role: 'Member', authMethod: 'Password', sessionKind: 'Standard', restricted: false, allowedActions: [] as string[], capabilities: [] as string[],
    effectiveAccess: { canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' }
  }
}));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session.email = 'member@example.test';
  authMocks.session.sessionKind = 'Standard';
  authMocks.session.restricted = false;
  authMocks.session.allowedActions = [];
  authMocks.session.capabilities = [];
  authMocks.session.effectiveAccess = { canReadChat: true, canReadCollaboration: true, collaborationScope: 'observer' };
  apiMocks.conversations.mockResolvedValue([{ id: 'conversation-1', title: 'Company HQ', kind: 'Company', memberEmployeeIds: [], createdBy: 'Owner', scopeType: 'Tenant', createdAt: '2026-11-25T10:00:00Z' }]);
  apiMocks.employees.mockResolvedValue([]);
  apiMocks.messages.mockRejectedValue(new Error('Messages unavailable'));
});

describe('MessagesPage thread states', () => {
  it('loads chat without employees.read and falls back to stable employee IDs', async () => {
    apiMocks.conversations.mockResolvedValue([{
      id: 'conversation-1', title: 'Company HQ', kind: 'Company', memberEmployeeIds: ['employee-1'],
      createdBy: 'Owner', scopeType: 'Tenant', createdAt: '2026-11-25T10:00:00Z'
    }]);
    apiMocks.messages.mockResolvedValue([{
      id: 'message-1', conversationId: 'conversation-1', seq: 1, sender: 'Agent', body: 'Primary chat remains readable',
      priority: 'P2', messageType: 'Agent', createdAt: '2026-11-25T10:01:00Z', replyToMessageId: null,
      mentionedEmployeeIds: ['employee-1'], evidenceRefs: []
    }]);
    renderPage(<MessagesPage />);

    expect((await screen.findAllByText('Company HQ')).length).toBeGreaterThan(0);
    expect(await screen.findByText('Primary chat remains readable')).toBeInTheDocument();
    expect(screen.getAllByText('employee-1').length).toBeGreaterThan(0);
    expect(apiMocks.employees).not.toHaveBeenCalled();
  });

  it('does not fail primary chat when the optional employee lookup fails', async () => {
    authMocks.session.capabilities = ['employees.read'];
    apiMocks.employees.mockRejectedValue(new Error('Employee lookup unavailable'));
    apiMocks.messages.mockResolvedValue([]);
    renderPage(<MessagesPage />);

    expect((await screen.findAllByText('Company HQ')).length).toBeGreaterThan(0);
    expect(apiMocks.employees).toHaveBeenCalledOnce();
    expect(screen.queryByText('Employee lookup unavailable')).not.toBeInTheDocument();
  });

  it('does not render an empty state together with a message error', async () => {
    renderPage(<MessagesPage />);
    expect(await screen.findByText('Messages unavailable')).toBeInTheDocument();
    expect(screen.queryByText('No messages')).not.toBeInTheDocument();
  });

  it('does not issue chat queries when session data is malformed', async () => {
    authMocks.session.capabilities = ['dashboard.read', 42] as unknown as string[];
    renderPage(<MessagesPage />);

    expect(await screen.findByText('Permission denied')).toBeInTheDocument();
    expect(apiMocks.conversations).not.toHaveBeenCalled();
    expect(apiMocks.employees).not.toHaveBeenCalled();
    expect(apiMocks.messages).not.toHaveBeenCalled();
  });

  it('does not issue chat queries for an emergency session with denied effective access', async () => {
    authMocks.session.sessionKind = 'Emergency';
    authMocks.session.restricted = true;
    authMocks.session.allowedActions = ['account.access'];
    authMocks.session.effectiveAccess = { canReadChat: false, canReadCollaboration: false, collaborationScope: 'none' };
    renderPage(<MessagesPage />);

    expect(await screen.findByText('Permission denied')).toBeInTheDocument();
    expect(apiMocks.conversations).not.toHaveBeenCalled();
    expect(apiMocks.employees).not.toHaveBeenCalled();
    expect(apiMocks.messages).not.toHaveBeenCalled();
  });

  it('never requests messages for a conversation id outside the authorized list', async () => {
    renderPage(<MessagesPage />, ['/messages?conversation=unknown-conversation']);

    expect(await screen.findByText('Conversation unavailable')).toBeInTheDocument();
    expect(apiMocks.messages).not.toHaveBeenCalled();
  });

  it('shows a localized observer empty state without write guidance', async () => {
    apiMocks.conversations.mockResolvedValue([]);
    renderPage(<MessagesPage />);

    expect(await screen.findByText('No shared collaboration conversations')).toBeInTheDocument();
    expect(screen.getByText(/Direct chats remain visible only to their participants/)).toBeInTheDocument();
    expect(screen.queryByText(/Create a group/)).not.toBeInTheDocument();
  });
});
