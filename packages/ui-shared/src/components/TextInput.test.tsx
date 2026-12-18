import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { FormField } from './Layout';
import { TextInput } from './TextInput';

describe('TextInput', () => {
  it('supports controlled values without mutating them internally', () => {
    const onChange = vi.fn();
    const { rerender } = render(<TextInput inputProps={{ 'aria-label': 'Name' }} value="Ada" onChange={onChange} />);
    const input = screen.getByRole('textbox', { name: 'Name' });

    fireEvent.change(input, { target: { value: 'Grace' } });

    expect(onChange).toHaveBeenCalledWith('Grace');
    expect(input).toHaveValue('Ada');
    rerender(<TextInput inputProps={{ 'aria-label': 'Name' }} value="Grace" onChange={onChange} />);
    expect(input).toHaveValue('Grace');
  });

  it('renders a visible external label for standalone search inputs', () => {
    render(<TextInput inputProps={{ 'aria-label': 'Search tenants' }} placeholder="Search tenants" />);
    const input = screen.getByRole('textbox', { name: 'Search tenants' });
    const label = screen.getByText('Search tenants', { selector: 'label' });
    expect(label).toHaveAttribute('for', input.id);
    expect(input).toHaveAttribute('aria-labelledby', label.id);
  });

  it('supports uncontrolled values', () => {
    render(<TextInput inputProps={{ 'aria-label': 'Name' }} defaultValue="Ada" />);
    const input = screen.getByRole('textbox', { name: 'Name' });

    fireEvent.change(input, { target: { value: 'Grace' } });

    expect(input).toHaveValue('Grace');
  });

  it('honors a directly supplied error state', () => {
    render(<TextInput inputProps={{ 'aria-label': 'Name' }} error />);
    const input = screen.getByRole('textbox', { name: 'Name' });

    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input.closest('.MuiOutlinedInput-root')).toHaveClass('Mui-error');
  });

  it('keeps FormField label and description associations', () => {
    render(
      <FormField label="Company name" hint="Visible to tenant members">
        <TextInput />
      </FormField>
    );

    const input = screen.getByRole('textbox', { name: 'Company name' });
    const label = screen.getByText('Company name', { selector: 'label' });
    const hint = screen.getByText('Visible to tenant members');
    expect(label).toHaveAttribute('for', input.id);
    expect(input).toHaveAttribute('aria-labelledby', label.id);
    expect(input).toHaveAttribute('aria-describedby', hint.id);
  });

  it('lets an explicit error prop override FormField invalid state', () => {
    render(
      <FormField label="Company name" error="Required">
        <TextInput error={false} />
      </FormField>
    );

    const input = screen.getByRole('textbox', { name: 'Company name' });
    expect(input).not.toHaveAttribute('aria-invalid');
    expect(input.closest('.MuiOutlinedInput-root')).not.toHaveClass('Mui-error');
  });
});
