import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { field, renderPage } from '../../test/renderPage';
import { OrganizationPage } from './OrganizationPage';
import { makeSessionSummary } from '../../test/authSession';
import type { SessionSummary } from '../../app/AuthContext';

const apiMocks = vi.hoisted(() => ({
  charter: vi.fn(), charterTemplates: vi.fn(), positions: vi.fn(), employees: vi.fn(), tenants: vi.fn(),
  startCompany: vi.fn(), updateCharter: vi.fn(), createPosition: vi.fn(), setPositionStatus: vi.fn(),
  mergePositions: vi.fn(), splitPosition: vi.fn(), createCandidate: vi.fn(), rehireEmployee: vi.fn(), createTenant: vi.fn(),
  localization: vi.fn()
}));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary({ role: 'Owner', displayName: 'Owner' });
  apiMocks.charter.mockResolvedValue({ mission: 'Build', constraints: [], monthlyBudgetMinor: 100, currency: 'USD', governance: {}, version: 1 });
  apiMocks.charterTemplates.mockRejectedValue(new Error('Templates unavailable'));
  apiMocks.positions.mockResolvedValue([]);
  apiMocks.employees.mockResolvedValue([]);
  apiMocks.tenants.mockResolvedValue([]);
  apiMocks.startCompany.mockResolvedValue({});
  apiMocks.updateCharter.mockResolvedValue({});
  apiMocks.createPosition.mockResolvedValue({});
  apiMocks.setPositionStatus.mockResolvedValue({});
  apiMocks.mergePositions.mockResolvedValue({});
  apiMocks.splitPosition.mockResolvedValue({});
  apiMocks.createCandidate.mockResolvedValue({});
  apiMocks.rehireEmployee.mockResolvedValue({});
  apiMocks.createTenant.mockResolvedValue({});
  apiMocks.localization.mockResolvedValue({ locale: 'en-US', timeZone: 'UTC', currency: 'USD', version: 1 });
});

describe('OrganizationPage charter-template isolation', () => {
  it('keeps organization content available when only templates fail', async () => {
    renderPage(<OrganizationPage />);
    expect(await screen.findByText('Templates unavailable')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Organization' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Create tenant' })).toBeInTheDocument();
    expect(screen.getByDisplayValue('Build')).toBeInTheDocument();
  });
});

function openView(label: string) {
  fireEvent.click(screen.getByRole('button', { name: label }));
}

const positions = [{
  id: 'position-1', name: 'Engineer', responsibilities: 'Build', capabilities: [],
  budgetMinor: 100, status: 'Open', version: 1
}];
const employees = [{ id: 'employee-1', displayName: 'Former Engineer', employeeNo: 'E-1', state: 'terminated' }];

describe('OrganizationPage write permissions', () => {
  it('lets a member without tenant.write read and create a tenant but not perform organization writes', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read'] });
    apiMocks.positions.mockResolvedValue(positions);
    apiMocks.employees.mockResolvedValue(employees);
    renderPage(<OrganizationPage />);

    expect(await screen.findByRole('heading', { name: 'Organization' })).toBeInTheDocument();
    expect(field('Tenant slug')).toBeEnabled();
    expect(field('Company name')).toBeEnabled();
    fireEvent.change(field('Tenant slug'), { target: { value: 'second-company' } });
    fireEvent.change(field('Company name'), { target: { value: 'Second Company' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create tenant' }));
    await waitFor(() => expect(apiMocks.createTenant).toHaveBeenCalledWith({ name: 'second-company', companyName: 'Second Company' }));

    expect(screen.getByRole('button', { name: 'Save charter' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Start or verify company' })).toBeDisabled();
    expect(screen.getByText('Starting the company, saving the charter, managing positions, and creating candidates require tenant.write. Tenant creation remains available to valid members.')).toBeInTheDocument();

    openView('Positions & hiring');
    for (const name of ['Freeze', 'Close', 'Merge', 'Split', 'Create position', 'Create candidate']) {
      expect(screen.getByRole('button', { name })).toBeDisabled();
    }

    openView('Rehire with Boss approval');
    expect(screen.getByRole('button', { name: 'Rehire employee' })).toBeDisabled();
    expect(screen.getByText('Rehire requires approval.hiring.rehire or an Owner/Co-owner account.')).toBeInTheDocument();
    expect(apiMocks.startCompany).not.toHaveBeenCalled();
    expect(apiMocks.updateCharter).not.toHaveBeenCalled();
    expect(apiMocks.createPosition).not.toHaveBeenCalled();
    expect(apiMocks.setPositionStatus).not.toHaveBeenCalled();
    expect(apiMocks.mergePositions).not.toHaveBeenCalled();
    expect(apiMocks.splitPosition).not.toHaveBeenCalled();
    expect(apiMocks.createCandidate).not.toHaveBeenCalled();
    expect(apiMocks.rehireEmployee).not.toHaveBeenCalled();
  });

  it('lets tenant.write perform ordinary organization writes but not rehire', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'tenant.write'] });
    apiMocks.positions.mockResolvedValue(positions);
    apiMocks.employees.mockResolvedValue(employees);
    renderPage(<OrganizationPage />);

    expect(await screen.findByRole('button', { name: 'Save charter' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Start or verify company' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Save charter' }));
    await waitFor(() => expect(apiMocks.updateCharter).toHaveBeenCalledOnce());

    openView('Positions & hiring');
    expect(screen.getByRole('button', { name: 'Freeze' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Close' })).toBeEnabled();
    fireEvent.change(field('Name'), { target: { value: 'Product Lead' } });
    expect(screen.getByRole('button', { name: 'Create position' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Create candidate' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Freeze' }));
    await waitFor(() => expect(apiMocks.setPositionStatus).toHaveBeenCalledWith('position-1', 'Frozen'));
    fireEvent.click(screen.getByRole('button', { name: 'Create position' }));
    await waitFor(() => expect(apiMocks.createPosition).toHaveBeenCalledWith(expect.objectContaining({ name: 'Product Lead' })));

    openView('Rehire with Boss approval');
    expect(screen.getByRole('button', { name: 'Rehire employee' })).toBeDisabled();
    expect(screen.getByText('Rehire requires approval.hiring.rehire or an Owner/Co-owner account.')).toBeInTheDocument();
    expect(apiMocks.rehireEmployee).not.toHaveBeenCalled();
  });

  it('lets the exact rehire capability rehire without tenant.write', async () => {
    authMocks.session = makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'approval.hiring.rehire'] });
    apiMocks.positions.mockResolvedValue(positions);
    apiMocks.employees.mockResolvedValue(employees);
    renderPage(<OrganizationPage />);
    await screen.findByRole('heading', { name: 'Organization' });
    openView('Rehire with Boss approval');

    fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'Terminated employee ID' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Former Engineer · E-1' }));
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Open position ID' }));
    fireEvent.click(await screen.findByRole('option', { name: 'Engineer' }));
    fireEvent.change(field('Boss approval ID'), { target: { value: 'approval-1' } });
    const rehire = screen.getByRole('button', { name: 'Rehire employee' });
    expect(rehire).toBeEnabled();
    fireEvent.click(rehire);
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Type Former Engineer to confirm' }), { target: { value: 'Former Engineer' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Rehire employee' }));
    await waitFor(() => expect(apiMocks.rehireEmployee).toHaveBeenCalledWith('employee-1', 'position-1', 'approval-1'));
    expect(apiMocks.startCompany).not.toHaveBeenCalled();
    expect(apiMocks.updateCharter).not.toHaveBeenCalled();
  });

  it('lets an Owner use ordinary organization writes and rehire', async () => {
    apiMocks.positions.mockResolvedValue(positions);
    apiMocks.employees.mockResolvedValue(employees);
    renderPage(<OrganizationPage />);

    expect(await screen.findByRole('button', { name: 'Save charter' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Start or verify company' })).toBeEnabled();
    expect(screen.queryByText('Starting the company, saving the charter, managing positions, and creating candidates require tenant.write. Tenant creation remains available to valid members.')).not.toBeInTheDocument();
    openView('Positions & hiring');
    expect(screen.getByRole('button', { name: 'Freeze' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Close' })).toBeEnabled();
    openView('Rehire with Boss approval');
    expect(screen.queryByText('Rehire requires approval.hiring.rehire or an Owner/Co-owner account.')).not.toBeInTheDocument();
  });

  it.each([
    ['restricted', makeSessionSummary({ role: 'Owner', sessionKind: 'Emergency', restricted: true, allowedActions: [] })],
    ['malformed', makeSessionSummary({ role: 'Member', capabilities: ['employees.read', 'tenant.write', ''] })]
  ])('denies every organization write for a %s session', async (_label, session) => {
    authMocks.session = session;
    apiMocks.positions.mockResolvedValue(positions);
    apiMocks.employees.mockResolvedValue(employees);
    renderPage(<OrganizationPage />);

    expect(await screen.findByRole('heading', { name: 'Organization' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create tenant' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Save charter' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Start or verify company' })).toBeDisabled();
    openView('Positions & hiring');
    for (const name of ['Freeze', 'Close', 'Merge', 'Split', 'Create position', 'Create candidate']) {
      expect(screen.getByRole('button', { name })).toBeDisabled();
    }
    openView('Rehire with Boss approval');
    expect(screen.getByRole('button', { name: 'Rehire employee' })).toBeDisabled();
    expect(apiMocks.createTenant).not.toHaveBeenCalled();
    expect(apiMocks.startCompany).not.toHaveBeenCalled();
    expect(apiMocks.updateCharter).not.toHaveBeenCalled();
    expect(apiMocks.createPosition).not.toHaveBeenCalled();
    expect(apiMocks.setPositionStatus).not.toHaveBeenCalled();
    expect(apiMocks.mergePositions).not.toHaveBeenCalled();
    expect(apiMocks.splitPosition).not.toHaveBeenCalled();
    expect(apiMocks.createCandidate).not.toHaveBeenCalled();
    expect(apiMocks.rehireEmployee).not.toHaveBeenCalled();
  });
});
