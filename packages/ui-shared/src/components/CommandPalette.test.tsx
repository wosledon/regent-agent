import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { CommandPalette } from './CommandPalette';

const labels = { search: 'Search pages', placeholder: 'Search pages and actions', empty: 'No matching pages', close: 'Close' };
const items = [
  { key: 'projects', label: 'Projects', path: '/projects', icon: 'projects' as const },
  { key: 'budget', label: 'Budget', path: '/budget', icon: 'budget' as const }
];

describe('CommandPalette', () => {
  it('filters authorized navigation and activates the chosen page', async () => {
    const onNavigate = vi.fn();
    render(<CommandPalette open items={items} labels={labels} onClose={vi.fn()} onNavigate={onNavigate} />);
    const input = screen.getByRole('textbox', { name: labels.placeholder });
    await userEvent.type(input, 'budg');
    expect(screen.queryByRole('option', { name: /Projects/ })).not.toBeInTheDocument();
    await userEvent.keyboard('{Enter}');
    expect(onNavigate).toHaveBeenCalledWith('/budget');
  });

  it('shows an empty result without offering unauthorized pages', async () => {
    render(<CommandPalette open items={items} labels={labels} onClose={vi.fn()} onNavigate={vi.fn()} />);
    await userEvent.type(screen.getByRole('textbox', { name: labels.placeholder }), 'secret');
    expect(screen.getByText(labels.empty)).toBeInTheDocument();
    expect(screen.queryByRole('option')).not.toBeInTheDocument();
  });
});
