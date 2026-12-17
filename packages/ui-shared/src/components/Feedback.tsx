import type { ReactNode } from 'react';
import { Alert, CircularProgress } from '@mui/material';
import { Stack } from './Layout';
import { Text } from './Text';

export type FeedbackTone = 'error' | 'warning' | 'info' | 'success';

export interface InlineLoadingProps {
  label: string;
}

export function InlineLoading({ label }: InlineLoadingProps) {
  return <Stack direction="row" spacing={1} alignItems="center" role="status" aria-busy="true" paddingY={0.5}><CircularProgress size={16} aria-hidden="true" /><Text variant="caption" color="text.secondary">{label}</Text></Stack>;
}

export interface AlertMessageProps {
  tone?: FeedbackTone;
  children: ReactNode;
  action?: ReactNode;
  compact?: boolean;
}

export function AlertMessage({ tone = 'error', children, action, compact = false }: AlertMessageProps) {
  return <Alert severity={tone} role="alert" action={action} sx={{ alignItems: 'center', ...(compact ? { py: 0.5, '& .MuiAlert-message': { width: '100%' } } : {}) }}>{children}</Alert>;
}
