import type { ReactNode } from 'react';
import { AppDialog } from '@regent/ui-shared';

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

export function OperationsDialog({ open, title, description, children, actions, loading = false, onClose, wide = false }: OperationsDialogProps) {
  return <AppDialog open={open} title={title} description={description} actions={actions} loading={loading} onClose={onClose} width={wide ? 'large' : 'medium'}>{children}</AppDialog>;
}
