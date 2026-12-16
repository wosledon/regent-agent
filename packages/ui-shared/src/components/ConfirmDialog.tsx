import { useId, useState, type ReactNode } from 'react';
import { Dialog, DialogActions, DialogContent, DialogTitle, Stack } from '@mui/material';
import { Button as RegentButton } from './Button';
import { FormField } from './Layout';
import { Text } from './Text';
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

interface ConfirmDialogBodyProps extends Omit<ConfirmDialogProps, 'open'> {
  titleId: string;
  descriptionId: string;
}

function ConfirmDialogBody({
  title,
  description,
  confirmLabel,
  cancelLabel = 'Cancel',
  tone = 'primary',
  loading = false,
  requireText,
  requireTextLabel,
  onConfirm,
  onClose,
  children,
  titleId,
  descriptionId
}: ConfirmDialogBodyProps) {
  const [confirmation, setConfirmation] = useState('');
  const blocked = Boolean(requireText && confirmation.trim() !== requireText);
  const close = () => {
    if (loading) return;
    onClose();
  };
  return (
    <>
      <DialogTitle id={titleId}>{title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 0.5 }}>
          {description ? <Text id={descriptionId} variant="secondary">{description}</Text> : null}
          {children}
          {requireText ? (
            <FormField label={requireTextLabel ?? requireText} required>
              <TextInput
                autoFocus
                fullWidth
                size="small"
                value={confirmation}
                onChange={setConfirmation}
                disabled={loading}
              />
            </FormField>
          ) : null}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        <RegentButton tone="neutral" onClick={close} disabled={loading}>{cancelLabel}</RegentButton>
        <RegentButton tone={tone === 'danger' ? 'danger' : 'primary'} onClick={onConfirm} loading={loading} disabled={blocked}>{confirmLabel}</RegentButton>
      </DialogActions>
    </>
  );
}

export function ConfirmDialog(props: ConfirmDialogProps) {
  const titleId = useId();
  const descriptionId = useId();
  return (
    <Dialog
      open={props.open}
      onClose={props.loading ? undefined : props.onClose}
      maxWidth="xs"
      fullWidth
      aria-labelledby={titleId}
      aria-describedby={props.description ? descriptionId : undefined}
    >
      {props.open ? <ConfirmDialogBody {...props} titleId={titleId} descriptionId={descriptionId} /> : null}
    </Dialog>
  );
}
