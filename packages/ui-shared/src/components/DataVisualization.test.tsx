import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { DonutChart } from './DonutChart';
import { ComparisonBarChart } from './ComparisonBarChart';

describe('data visualizations', () => {
  it('shares donut values through accessible controls', async () => {
    render(<DonutChart ariaLabel="Budget allocation" centerLabel="Allocated" centerValue="60%" segments={[
      { id: 'spent', label: 'Spent', value: 60, color: '#B84327' },
      { id: 'remaining', label: 'Remaining', value: 40, color: '#2E6B55' }
    ]} />);
    expect(screen.getByRole('img', { name: 'Budget allocation' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Spent: 60' }));
    expect(screen.getByRole('button', { name: 'Spent: 60' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('exposes compared values and keeps an over-budget value readable', async () => {
    render(<ComparisonBarChart ariaLabel="Project budgets" data={[
      { id: 'one', label: 'Platform', value: 120, displayValue: 'USD 120', limit: 100, displayLimit: 'USD 100' }
    ]} />);
    const control = screen.getByRole('button', { name: 'Platform: Used USD 120, Budget USD 100' });
    expect(control).toHaveTextContent('USD 120 / USD 100');
    await userEvent.click(control);
    expect(control).toHaveAttribute('aria-pressed', 'true');
  });
});
