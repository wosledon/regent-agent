import type { ReactNode } from 'react';
import { Drawer } from '@mui/material';

export interface DetailDrawerProps {
  open: boolean;
  onClose: () => void;
  children: ReactNode;
  width?: number;
  label?: string;
}

export function DetailDrawer({ open, onClose, children, width = 640, label }: DetailDrawerProps) {
  return <Drawer anchor="right" open={open} onClose={onClose} aria-label={label} slotProps={{ paper: { sx: { width: { xs: '100%', sm: width }, p: 0, borderLeft: 1, borderColor: 'divider' } } }}>{children}</Drawer>;
}
