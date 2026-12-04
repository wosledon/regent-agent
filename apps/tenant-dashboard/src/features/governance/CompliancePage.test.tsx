import { fireEvent, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { field, renderPage } from '../../test/renderPage';
import { CompliancePage } from './CompliancePage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({ compliance: vi.fn(), updateCompliance: vi.fn() }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));

const profile = {
  tenantId: 'tenant-1', preset: 'baseline', allowedProviders: ['OpenAI', 'Anthropic'],
  allowedRegions: ['us-east-1'], onlineRetentionDays: 90, auditProfile: 'standard',
  backupRequired: true, externalSharingAllowed: false, version: 1, status: 'Active'
};

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
  apiMocks.compliance.mockResolvedValue(profile);
  apiMocks.updateCompliance.mockResolvedValue({ ...profile, onlineRetentionDays: 365, version: 2 });
});

describe('CompliancePage write permissions', () => {
  it('keeps profile and evidence readable while disabling edits for a member without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    renderPage(<CompliancePage />);

    expect(await screen.findByRole('heading', { name: 'Compliance' })).toBeInTheDocument();
    expect(screen.getByText(/Your current role can view this data but does not have permission to make changes/)).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Preset' })).toHaveAttribute('aria-disabled', 'true');
    expect(screen.getByRole('combobox', { name: 'Audit profile' })).toHaveAttribute('aria-disabled', 'true');
    expect(field('Online retention days')).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Save policy' })).toBeDisabled();

    fireEvent.click(screen.getByRole('button', { name: 'Save policy' }));
    expect(apiMocks.updateCompliance).not.toHaveBeenCalled();
  });

  it('allows a member with tenant.write to update the compliance profile', async () => {
    renderPage(<CompliancePage />);
    await screen.findByRole('heading', { name: 'Compliance' });
    fireEvent.change(field('Online retention days'), { target: { value: '365' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save policy' }));

    await waitFor(() => expect(apiMocks.updateCompliance).toHaveBeenCalledWith(expect.objectContaining({ onlineRetentionDays: 365 })));
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('never updates compliance data for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderPage(<CompliancePage />);

    expect(await screen.findByRole('heading', { name: 'Compliance' })).toBeInTheDocument();
    expect(field('Online retention days')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Save policy' }));
    expect(apiMocks.updateCompliance).not.toHaveBeenCalled();
  });
});
