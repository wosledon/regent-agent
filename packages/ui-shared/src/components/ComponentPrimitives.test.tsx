import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { AppDialog } from './Dialog';
import { Button } from './Button';
import { CheckboxField } from './CheckboxField';
import { FormGroup } from './FormGroup';
import { TextInput } from './TextInput';
import { ProgressBar, ScrollRegion } from './DataVisuals';
import { DetailList } from './DetailList';
import { AppThemeProvider } from '../theme/AppThemeProvider';

describe('shared component primitives', () => {
  it('wraps native checkbox behavior without leaking a native control to consumers', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<CheckboxField label="I saved the recovery codes" checked={false} onChange={onChange} />);
    await user.click(screen.getByRole('checkbox', { name: 'I saved the recovery codes' }));
    expect(onChange).toHaveBeenCalledWith(true);
  });

  it('disables a complete form group and exposes consistent dialog actions', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<><FormGroup disabled><TextInput inputProps={{ 'aria-label': 'Reason' }} /></FormGroup><AppDialog open title="Approve restore" onClose={onClose} actions={<Button>Approve</Button>}>Evidence</AppDialog></>);
    expect(screen.getByRole('textbox', { name: 'Reason', hidden: true })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Approve' }));
    expect(screen.getByRole('dialog', { name: 'Approve restore' })).toBeVisible();
  });

  it('does not turn desktop detail widths into mobile heights', () => {
    render(<AppThemeProvider><DetailList columns={2} items={[{ label: 'Owner', value: 'SRE' }, { label: 'Status', value: 'Active' }]} /></AppThemeProvider>);
    expect(screen.getByText('Owner').parentElement).toHaveAttribute('data-mobile-layout', 'natural-height');
  });

  it('provides bounded scrolling and normalized progress semantics', () => {
    render(<ScrollRegion maxHeight={320} label="Alert history"><ProgressBar label="Budget" value={25} maximum={50} /></ScrollRegion>);
    expect(screen.getByLabelText('Alert history')).toHaveStyle({ maxHeight: '320px', overflowY: 'auto' });
    expect(screen.getByRole('progressbar', { name: 'Budget' })).toHaveAttribute('aria-valuenow', '25');
  });
});
