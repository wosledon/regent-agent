import { useTranslation } from 'react-i18next';
import { AlertMessage, Button, FreshnessBadge, LoadingState, Stack, Text } from '@regent/ui-shared';

export interface LocalizedLoadingStateProps {
  label?: string;
  inline?: boolean;
  rows?: number;
}

export function LocalizedLoadingState({ label, inline = false, rows = 3 }: LocalizedLoadingStateProps) {
  const { t } = useTranslation();
  return <LoadingState label={label ?? t('common.loading')} inline={inline} variant={inline ? 'spinner' : 'skeleton'} rows={rows} />;
}

export interface LocalizedErrorStateProps {
  message: string;
  onRetry?: () => void;
  inline?: boolean;
  stale?: boolean;
  permissionDenied?: boolean;
  requestId?: string | null;
}

export function LocalizedErrorState({ message, onRetry, inline = false, stale = false, permissionDenied = false, requestId }: LocalizedErrorStateProps) {
  const { t } = useTranslation();
  const denied = permissionDenied || message === t('common.errors.permissionDenied');
  return (
    <AlertMessage
      tone={denied || stale ? 'warning' : 'error'}
      compact={inline}
      action={onRetry ? <Button tone="neutral" size="small" onClick={onRetry}>{t('common.retry')}</Button> : undefined}
    >
      <Stack direction="row" spacing={1} alignItems="center" wrap>
        {stale ? <FreshnessBadge freshness="stale" label={t('common.domain.stale')} /> : null}
        <Text component="span" variant="secondary" color="inherit">{message}</Text>
        {requestId ? <Text component="code" variant="mono" selectable>{t('common.requestIdValue', { id: requestId })}</Text> : null}
      </Stack>
    </AlertMessage>
  );
}
