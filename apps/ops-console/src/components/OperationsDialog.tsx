import { useId, type ReactNode } from 'react';
import { Dialog, DialogActions, DialogContent, DialogTitle, Stack } from '@mui/material';
import { Text } from '@regent/ui-shared';

export interface OperationsDialogProps {
  open: boolean;
  title: string;
  description?: string;
  children: ReactNode;
  actions: ReactNode;
  loading?: boolean;
  onClose: () => void;
  wide?: boolean;
}

export function OperationsDialog({
  open, title, description, children, actions, loading = false, onClose, wide = false
}: OperationsDialogProps) {
  const titleId = useId();
  const descriptionId = useId();
  return (
    <Dialog
      open={open}
      onClose={loading ? undefined : onClose}
      maxWidth={wide ? 'md' : 'sm'}
      fullWidth
      aria-labelledby={titleId}
      aria-describedby={description ? descriptionId : undefined}
    >
      <DialogTitle id={titleId}>{title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 0.5 }}>
          {description ? <Text id={descriptionId} variant="secondary">{description}</Text> : null}
          {children}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>{actions}</DialogActions>
    </Dialog>
  );
}
