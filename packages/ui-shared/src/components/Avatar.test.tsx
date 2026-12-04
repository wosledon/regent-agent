import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Avatar } from './Avatar';

describe('Avatar', () => {
  it('exposes the status without changing the visual initials', () => {
    render(<Avatar name="Engineering Lead" status="Busy" />);
    const avatar = screen.getByRole('img', { name: 'Engineering Lead, Busy' });
    expect(avatar).toHaveTextContent('EL');
    expect(avatar).toHaveAttribute('title', 'Busy');
  });
});
