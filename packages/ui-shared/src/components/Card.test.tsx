import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Card } from './Card';
import { MetricCard } from './MetricCard';

describe('Card heading semantics', () => {
  it('uses an h2 for section headings by default', () => {
    render(<Card title="Billing summary">Content</Card>);
    expect(screen.getByRole('heading', { name: 'Billing summary', level: 2 })).toBeInTheDocument();
  });

  it('keeps MetricCard values out of the heading hierarchy', () => {
    render(<MetricCard label="Active projects" value="12" />);
    expect(screen.queryByRole('heading', { name: '12' })).not.toBeInTheDocument();
  });
});
