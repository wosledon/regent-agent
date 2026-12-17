import { Card, Icon, Stack, Text } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';

export interface LocalizedPermissionDeniedProps {
  compact?: boolean;
  description?: string;
}

export function LocalizedPermissionDenied({ compact = false, description }: LocalizedPermissionDeniedProps) {
  const { t } = useTranslation();
  return (
    <Card tone="warning" padding={compact ? 'small' : 'normal'} maxWidth={560} centered>
      <Stack spacing={1.5} alignItems="flex-start">
        <Icon name="security" size={32} tone="warning" />
        <Text variant="h2" component="h2">{t('access.permissionDenied.title')}</Text>
        <Text variant="secondary">{description ?? t('access.permissionDenied.description')}</Text>
      </Stack>
    </Card>
  );
}
