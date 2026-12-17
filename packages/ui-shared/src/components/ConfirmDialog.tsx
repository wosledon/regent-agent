import { useState, type ReactNode } from 'react';
import { AppDialog } from './Dialog';
import { Button as RegentButton } from './Button';
import { FormField } from './Layout';
import { TextInput } from './TextInput';

export interface ConfirmDialogProps {
  open: boolean;
  title: string;
  description?: ReactNode;
  confirmLabel: string;
  cancelLabel?: string;
  tone?: 'primary' | 'danger';
  loading?: boolean;
  requireText?: string;
  requireTextLabel?: string;
  onConfirm: () => void;
  onClose: () => void;
  children?: ReactNode;
}

function OpenConfirmDialog(props: ConfirmDialogProps) {
  const [confirmation, setConfirmation] = useState('');
  const blocked = Boolean(props.requireText && confirmation.trim() !== props.requireText);
  const close = () => { if (!props.loading) props.onClose(); };
  return <AppDialog
    open
    title={props.title}
    description={props.description}
    loading={props.loading}
    onClose={close}
    actions={<>
      <RegentButton tone="neutral" onClick={close} disabled={props.loading}>{props.cancelLabel ?? 'Cancel'}</RegentButton>
      <RegentButton tone={props.tone === 'danger' ? 'danger' : 'primary'} onClick={props.onConfirm} loading={props.loading} disabled={blocked}>{props.confirmLabel}</RegentButton>
    </>}
  >
    {props.children}
    {props.requireText ? <FormField label={props.requireTextLabel ?? props.requireText} required><TextInput autoFocus fullWidth size="small" value={confirmation} onChange={setConfirmation} disabled={props.loading} /></FormField> : null}
  </AppDialog>;
}

export function ConfirmDialog(props: ConfirmDialogProps) {
  if (!props.open) return <AppDialog open={false} title={props.title} onClose={props.onClose}>{null}</AppDialog>;
  return <OpenConfirmDialog {...props} />;
}
