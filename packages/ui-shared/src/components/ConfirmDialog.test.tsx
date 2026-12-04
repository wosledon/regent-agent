import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { ConfirmDialog, type ConfirmDialogProps } from './ConfirmDialog';

const props: ConfirmDialogProps = {
  open: true,
  title: 'Delete record?',
  confirmLabel: 'Delete',
  cancelLabel: 'Cancel',
  requireText: 'DELETE',
  onConfirm: vi.fn(),
  onClose: vi.fn()
};

describe('ConfirmDialog', () => {
  it('uses an instruction label and resets typed confirmation after an external close', () => {
    const { rerender } = render(<ConfirmDialog {...props} />);
    const input = screen.getByRole('textbox', { name: 'DELETE' });

    fireEvent.change(input, { target: { value: 'DELETE' } });
    expect(input).toHaveValue('DELETE');
    expect(screen.getByRole('button', { name: 'Delete' })).toBeEnabled();

    rerender(<ConfirmDialog {...props} open={false} />);
    rerender(<ConfirmDialog {...props} open />);

    expect(screen.getByRole('textbox', { name: 'DELETE' })).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Delete' })).toBeDisabled();
  });

  it('accepts a localized typed-confirmation instruction', () => {
    render(<ConfirmDialog {...props} requireTextLabel="输入 DELETE 以确认" />);
    expect(screen.getByRole('textbox', { name: '输入 DELETE 以确认' })).toBeInTheDocument();
  });
});
