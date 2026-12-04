import { fireEvent, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { field, findField, renderPage } from '../../test/renderPage';
import { LifecyclePage } from './LifecyclePage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({ lifecycle: vi.fn(), recordLicense: vi.fn(), recordRights: vi.fn() }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
  apiMocks.lifecycle.mockResolvedValue({ deletionRequests: [], deletionProofs: [], legalHolds: [], archives: [], backups: [], rights: [] });
  apiMocks.recordLicense.mockResolvedValue({});
  apiMocks.recordRights.mockResolvedValue({});
});

describe('LifecyclePage write permissions', () => {
  it('keeps lifecycle records readable while disabling writes for a member without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    apiMocks.lifecycle.mockResolvedValue({
      deletionRequests: [{ id: 'deletion-1', resourceType: 'Tenant', resourceId: 'tenant-1', status: 'SoftDeleted', restoreUntil: '2026-12-01T00:00:00Z' }],
      deletionProofs: [],
      legalHolds: [{ id: 'hold-1', resourceRef: 'tenant-1', status: 'Active' }],
      archives: [{ id: 'archive-1', period: '2026-10', tier: 'Archive', status: 'Archived' }],
      backups: [{ id: 'backup-1', profile: 'local', rpoMinutes: 60, rtoMinutes: 240, status: 'Completed', restoreVerified: false }],
      rights: [{ id: 'rights-1', artifactRef: 'artifact:release-1', thirdPartyRights: 'Unknown', publishStatus: 'Blocked' }]
    });
    renderPage(<LifecyclePage />);

    expect(await screen.findByText('artifact:release-1')).toBeInTheDocument();
    expect((await screen.findAllByText(/tenant-1/)).length).toBeGreaterThan(0);
    expect(screen.getByText(/Your current role can view this data but does not have permission to make changes/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request soft deletion' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Create legal hold' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Create retention policy' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Create archive manifest' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Create local backup manifest' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Record rights' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Record license' })).toBeDisabled();
    expect(field('Resource ID')).toBeDisabled();
    expect(field('License artifact')).toBeDisabled();

    fireEvent.click(screen.getByRole('button', { name: 'Record license' }));
    expect(apiMocks.recordLicense).not.toHaveBeenCalled();
  });

  it('allows a member with tenant.write to record lifecycle rights', async () => {
    renderPage(<LifecyclePage />);
    await findField('Artifact reference');
    fireEvent.change(field('Artifact reference'), { target: { value: 'artifact:release-3' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record rights' }));

    await waitFor(() => expect(apiMocks.recordRights).toHaveBeenCalledWith(expect.objectContaining({ artifactRef: 'artifact:release-3' })));
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('never mutates lifecycle data for a %s session', async (_label, session) => {
    authMocks.session = session;
    apiMocks.lifecycle.mockResolvedValue({
      deletionRequests: [{ id: 'deletion-1', resourceType: 'Tenant', resourceId: 'tenant-1', status: 'SoftDeleted', restoreUntil: null }],
      deletionProofs: [], legalHolds: [], archives: [], backups: [], rights: []
    });
    renderPage(<LifecyclePage />);

    expect((await screen.findAllByText(/tenant-1/)).length).toBeGreaterThan(0);
    expect(screen.getByRole('button', { name: 'Request soft deletion' })).toBeDisabled();
    expect(field('Resource ID')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Request soft deletion' }));
    expect(apiMocks.recordLicense).not.toHaveBeenCalled();
    expect(apiMocks.recordRights).not.toHaveBeenCalled();
  });
});

describe('LifecyclePage license attestations', () => {
  it('requires explicit contributor and trademark attestations', async () => {
    renderPage(<LifecyclePage />);
    await findField('License artifact');
    fireEvent.change(field('License artifact'), { target: { value: 'artifact:release-1' } });
    fireEvent.change(field('Notice reference'), { target: { value: 'evidence:notice-1' } });
    fireEvent.change(field('SBOM reference'), { target: { value: 'evidence:sbom-1' } });
    const record = screen.getByRole('button', { name: 'Record license' });
    expect(record).toBeDisabled();

    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Contributor attestation' }));
    fireEvent.click(await screen.findByRole('option', { name: 'I confirm contributor rights for this artifact' }));
    expect(record).toBeDisabled();
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Trademark attestation' }));
    fireEvent.click(await screen.findByRole('option', { name: 'I completed the trademark review' }));
    expect(record).toBeEnabled();
    fireEvent.click(record);
    await waitFor(() => expect(apiMocks.recordLicense).toHaveBeenCalledWith(expect.objectContaining({
      artifactRef: 'artifact:release-1', contributorConfirmed: true, trademarkReviewed: true
    })));
    expect(field('License artifact')).toHaveValue('');
    expect(field('Notice reference')).toHaveValue('');
    expect(field('SBOM reference')).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Record license' })).toBeDisabled();
  });

  it('clears artifact-scoped rights evidence after recording', async () => {
    renderPage(<LifecyclePage />);
    await findField('Artifact reference');
    fireEvent.change(field('Artifact reference'), { target: { value: 'artifact:release-2' } });
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Third-party rights' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Cleared' }));
    fireEvent.change(field('Evidence'), { target: { value: 'evidence:rights-2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record rights' }));

    await waitFor(() => expect(apiMocks.recordRights).toHaveBeenCalledWith(expect.objectContaining({
      artifactRef: 'artifact:release-2', thirdPartyRights: 'Cleared', sourceRefs: ['evidence:rights-2']
    })));
    expect(field('Artifact reference')).toHaveValue('');
    expect(screen.getByRole('combobox', { name: 'Third-party rights' })).toHaveTextContent('Unknown');
    expect(screen.queryByLabelText('Evidence')).not.toBeInTheDocument();
  });
});
