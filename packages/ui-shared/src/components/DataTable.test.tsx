import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { DataTable } from './DataTable';

describe('DataTable', () => {
  it('renders a shared empty state instead of an empty table', () => {
    render(<DataTable<{ id: string; name: string }> rows={[]} columns={[{ id: 'name', header: 'Name', render: row => row.name }]} getRowId={row => row.id} emptyTitle="No projects" emptyDescription="Create a project first." />);
    expect(screen.getByRole('heading', { name: 'No projects' })).toBeInTheDocument();
    expect(screen.getByText('Create a project first.')).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('renders rows with stable IDs when data exists', () => {
    render(<DataTable rows={[{ id: 'project-1', name: 'Project A' }]} columns={[{ id: 'name', header: 'Name', render: row => row.name }]} getRowId={row => row.id} />);
    expect(screen.getByRole('table', { name: 'Data table' })).toBeInTheDocument();
    expect(screen.getByRole('cell', { name: 'Project A' })).toBeInTheDocument();
  });

  it('announces the built-in loading state and names the loading table', () => {
    render(<DataTable<{ id: string; name: string }> rows={[]} columns={[{ id: 'name', header: 'Name', render: row => row.name }]} getRowId={row => row.id} loading />);

    expect(screen.getByRole('status')).toHaveTextContent('Loading data');
    expect(screen.getByRole('table', { name: 'Data table' })).toHaveAttribute('aria-busy', 'true');
  });

  it('uses localized aria and loading labels supplied by the application', () => {
    render(<DataTable<{ id: string; name: string }> rows={[]} columns={[{ id: 'name', header: '姓名', render: row => row.name }]} getRowId={row => row.id} loading ariaLabel="数据表" loadingLabel="正在加载数据" />);

    expect(screen.getByRole('status')).toHaveTextContent('正在加载数据');
    expect(screen.getByRole('table', { name: '数据表' })).toHaveAttribute('aria-busy', 'true');
  });
});
