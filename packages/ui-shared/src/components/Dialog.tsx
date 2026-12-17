import { useId, type ReactNode } from 'react';
import { Dialog, DialogActions, DialogContent, DialogTitle, Stack } from '@mui/material';
import { Text } from './Text';

export interface AppDialogProps {
  open: boolean;
  title: string;
  description?: ReactNode;
  children: ReactNode;
  actions?: ReactNode;
  loading?: boolean;
  onClose: () => void;
  width?: 'small' | 'medium' | 'large';
  testId?: string;
}

export function AppDialog({ open, title, description, children, actions, loading = false, onClose, width = 'small', testId }: AppDialogProps) {
  const titleId = useId();
  const descriptionId = useId();
  return (
    <Dialog
      open={open}
      onClose={loading ? undefined : onClose}
      maxWidth={width === 'large' ? 'md' : width === 'medium' ? 'sm' : 'xs'}
      fullWidth
      aria-labelledby={titleId}
      aria-describedby={description ? descriptionId : undefined}
      data-testid={testId}
    >
      <DialogTitle id={titleId}>{title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 0.5 }}>
          {description ? <Text id={descriptionId} variant="secondary" component={typeof description === 'string' ? 'p' : 'div'}>{description}</Text> : null}
          {children}
        </Stack>
      </DialogContent>
      {actions ? <DialogActions sx={{ px: { xs: 2, sm: 3 }, pb: { xs: 2, sm: 2.5 }, flexDirection: { xs: 'column-reverse', sm: 'row' }, alignItems: 'stretch', gap: 1, '& > *': { m: '0 !important', width: { xs: '100%', sm: 'auto' }, minHeight: { xs: 44, sm: 38 } } }}>{actions}</DialogActions> : null}
    </Dialog>
  );
}
