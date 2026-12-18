import { fireEvent, screen, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { field, renderPage } from '../../test/renderPage';
import { DeliveryPage } from './DeliveryPage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({ delivery: vi.fn(), addAcceptanceReport: vi.fn(), addFinding: vi.fn() }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
vi.mock('@regent/ui-shared', async importOriginal => {
  const actual = await importOriginal<typeof import('@regent/ui-shared')>();
  return {
    ...actual,
    ContentContainer: ({ children }: { children?: ReactNode }) => <div>{children}</div>,
    Card: ({ children }: { children?: ReactNode }) => <div>{children}</div>,
    Grid: ({ children }: { children?: ReactNode }) => <div>{children}</div>,
    Stack: ({ children }: { children?: ReactNode }) => <div>{children}</div>,
    DetailList: () => null,
    PageHeader: () => null,
    Select: ({ label, value, onChange, options, disabled }: {
      label: string;
      value: string;
      onChange: (value: string) => void;
      options: ReadonlyArray<{ value: string; label: string }>;
      disabled?: boolean;
    }) => <select aria-label={label} value={value} onChange={event => onChange(event.target.value)} disabled={disabled}>
      {options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
    </select>
  };
});
vi.mock('../common/LocalizedDataTable', () => ({
  LocalizedDataTable: ({ rows }: { rows: ReadonlyArray<{ id?: string; title?: string; claim?: string }> }) => (
    <div>{rows.map(row => <div key={row.id ?? row.title ?? row.claim}>{row.title ?? row.claim}</div>)}</div>
  )
}));
vi.mock('../../hooks/useTenantFormatting', () => ({
  useTenantFormatting: () => ({
    number: (value: unknown) => String(value ?? ''),
    date: (value: unknown) => String(value ?? ''),
    dateTime: (value: unknown) => String(value ?? ''),
    moneyMinor: (value: unknown) => String(value ?? '')
  })
}));

function renderDeliveryPage() {
  return renderPage(
    <Routes>
      <Route path="/projects/:projectId/delivery" element={<DeliveryPage />} />
    </Routes>,
    ['/projects/project-1/delivery']
  );
}

async function openResearchRecords() {
  fireEvent.click(await screen.findByRole('button', { name: 'Evidence summary' }));
}

async function openResearchFindings() {
  fireEvent.click(await screen.findByRole('button', { name: 'Research finding' }));
}

async function openAcceptance() {
  fireEvent.click(await screen.findByRole('button', { name: 'Acceptance & release' }));
}

async function selectRequirement() {
  const selects = screen.getAllByRole('combobox', { name: 'Requirement' });
  fireEvent.change(selects[selects.length - 1], { target: { value: 'req-1' } });
}

function fillAcceptanceDraft() {
  fireEvent.change(field('Functional score'), { target: { value: '90' } });
  fireEvent.change(field('Usability score'), { target: { value: '91' } });
  fireEvent.change(field('Design score'), { target: { value: '92' } });
  fireEvent.change(field('Accessibility score'), { target: { value: '93' } });
  fireEvent.change(field('Evidence ID'), { target: { value: 'evidence-1' } });
  fireEvent.change(field('Evidence location'), { target: { value: 'report://acceptance-1' } });
}

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['tenant.write'] });
  apiMocks.delivery.mockResolvedValue({
    findings: [], reviews: [], requirements: [{ id: 'req-1', title: 'Requirement 1', status: 'Ready' }],
    acceptanceReports: [], evidence: [], plans: [], tasks: [], defects: [], releases: [], retrospectives: []
  });
  apiMocks.addAcceptanceReport.mockResolvedValue({});
  apiMocks.addFinding.mockResolvedValue({});
});

describe('DeliveryPage write permissions', () => {
  it('keeps delivery data readable while disabling every write control for a member without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: [] });
    renderDeliveryPage();

    expect(await screen.findByRole('heading', { name: 'Research findings' })).toBeInTheDocument();
    await openResearchRecords();
    expect(screen.getAllByText('Requirement 1').length).toBeGreaterThan(0);
    await openResearchFindings();
    expect(screen.getByText(/Your current role can view this data but does not have permission to make changes/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Add finding' })).toBeDisabled();
    expect(field('Claim')).toBeDisabled();
    expect(field('Source A')).toBeDisabled();
    expect(screen.getByRole('combobox', { name: 'Key claim' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Add finding' }));
    expect(apiMocks.addFinding).not.toHaveBeenCalled();

    await openAcceptance();
    expect(screen.getByRole('button', { name: 'Submit acceptance report' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Run release gate' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Terminate and save retrospective' })).toBeDisabled();
  });

  it('allows a member with tenant.write to submit a delivery mutation', async () => {
    renderDeliveryPage();
    await screen.findByRole('heading', { name: 'Research findings' });
    fireEvent.change(field('Claim'), { target: { value: 'Owners need explicit delivery control.' } });
    fireEvent.change(field('Source A'), { target: { value: 'interview://owner-1' } });

    fireEvent.click(screen.getByRole('button', { name: 'Add finding' }));
    await waitFor(() => expect(apiMocks.addFinding).toHaveBeenCalledOnce());
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['tenant.write', ''] })]
  ])('never mutates delivery data for a %s session', async (_label, session) => {
    authMocks.session = session;
    renderDeliveryPage();

    expect(await screen.findByRole('heading', { name: 'Research findings' })).toBeInTheDocument();
    await openResearchRecords();
    expect(screen.getAllByText('Requirement 1').length).toBeGreaterThan(0);
    await openResearchFindings();
    expect(screen.getByRole('button', { name: 'Add finding' })).toBeDisabled();
    expect(field('Claim')).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Add finding' }));
    expect(apiMocks.addFinding).not.toHaveBeenCalled();
  });
});

describe('DeliveryPage acceptance lifecycle', () => {
  it('keeps one idempotent ID across retries and resets the draft after success', async () => {
    let rejectFirst: (reason: unknown) => void = () => undefined;
    let resolveSecond: (value: unknown) => void = () => undefined;
    apiMocks.addAcceptanceReport
      .mockReturnValueOnce(new Promise((_, reject) => { rejectFirst = reject; }))
      .mockReturnValueOnce(new Promise(resolve => { resolveSecond = resolve; }));

    renderDeliveryPage();
    await openAcceptance();
    await screen.findByRole('heading', { name: 'Independent acceptance' });
    expect(screen.queryByLabelText('Reviewer')).not.toBeInTheDocument();
    await selectRequirement();
    fillAcceptanceDraft();

    const submit = screen.getByRole('button', { name: 'Submit acceptance report' });
    fireEvent.click(submit);
    fireEvent.click(submit);
    await waitFor(() => expect(apiMocks.addAcceptanceReport).toHaveBeenCalledOnce());
    const firstReport = apiMocks.addAcceptanceReport.mock.calls[0][1];
    expect(firstReport).not.toHaveProperty('reviewer');

    rejectFirst(new Error('Acceptance result unknown'));
    expect(await screen.findByText('Acceptance result unknown')).toBeInTheDocument();
    fireEvent.click(submit);
    await waitFor(() => expect(apiMocks.addAcceptanceReport).toHaveBeenCalledTimes(2));
    expect(apiMocks.addAcceptanceReport.mock.calls[1][1].id).toBe(firstReport.id);

    resolveSecond({});
    expect(await screen.findByText('Acceptance report submitted.')).toBeInTheDocument();
    expect(field('Functional score')).toHaveValue('');
    expect(field('Evidence ID')).toHaveValue('');
    expect(submit).toBeDisabled();

    await selectRequirement();
    fillAcceptanceDraft();
    fireEvent.click(submit);
    await waitFor(() => expect(apiMocks.addAcceptanceReport).toHaveBeenCalledTimes(3));
    expect(apiMocks.addAcceptanceReport.mock.calls[2][1].id).not.toBe(firstReport.id);
  });
});
