import { Alert, Stack } from '@mui/material';
import { Button } from './Button';
import { Text } from './Text';

export interface ErrorStateProps {
  message: string;
  onRetry?: () => void;
  status?: number;
  title?: string;
  retryLabel?: string;
  permissionDenied?: boolean;
  compact?: boolean;
}

export function ErrorState({ message, onRetry, status, title, retryLabel = 'Retry', permissionDenied, compact = false }: ErrorStateProps) {
  const isPermissionDenied = status === 403 || permissionDenied === true;
  return (
    <Alert
      severity={isPermissionDenied ? 'warning' : 'error'}
      role="alert"
      action={onRetry ? <Button tone="neutral" size="small" onClick={onRetry}>{retryLabel}</Button> : undefined}
      sx={{ alignItems: 'center', px: compact ? 1.5 : 2, py: compact ? 1 : 2 }}
    >
      <Stack spacing={0.25}>
        <Text variant="bodyStrong">{title ?? (isPermissionDenied ? 'Permission denied' : 'Something went wrong')}</Text>
        <Text variant="secondary" sx={{ color: 'inherit' }}>
          {isPermissionDenied ? 'You do not have access to this resource.' : message}
        </Text>
      </Stack>
    </Alert>
  );
}
