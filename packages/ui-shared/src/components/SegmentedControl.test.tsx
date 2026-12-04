import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { SegmentedControl } from './SegmentedControl';

describe('SegmentedControl', () => {
  it('keeps options compact, non-wrapping and semantically pressed', () => {
    render(
      <SegmentedControl
        ariaLabel="Workspace view"
        value="office"
        options={[{ value: 'office', label: 'Office' }, { value: 'org', label: 'Organization' }]}
        onChange={() => undefined}
      />
    );

    expect(screen.getByRole('group', { name: 'Workspace view' })).toHaveStyle({ flexWrap: 'nowrap' });
    expect(screen.getByRole('button', { name: 'Office' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: 'Organization' })).toHaveAttribute('aria-pressed', 'false');
    expect(screen.getByRole('button', { name: 'Office' })).toHaveStyle({ minWidth: 0 });
  });
});
