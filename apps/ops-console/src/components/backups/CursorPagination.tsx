import { useTranslation } from 'react-i18next';
import { Button, Stack, Text } from '@regent/ui-shared';

export interface CursorPaginationProps {
  page: number;
  hasPrevious: boolean;
  hasNext: boolean;
  isFetching: boolean;
  isMobile: boolean;
  onPrevious: () => void;
  onNext: () => void;
}

export function CursorPagination({ page, hasPrevious, hasNext, isFetching, isMobile, onPrevious, onNext }: CursorPaginationProps) {
  const { t } = useTranslation();
  const actionStyle = isMobile ? { width: '100%', minHeight: 44 } : undefined;
  return (
    <Stack direction={isMobile ? 'column' : 'row'} spacing={1} alignItems={isMobile ? 'stretch' : 'center'} sx={{ justifyContent: 'space-between' }}>
      <Button tone="neutral" onClick={onPrevious} disabled={!hasPrevious || isFetching} sx={actionStyle}>{t('backupsPage.previous')}</Button>
      <Text variant="caption">{t('backupsPage.page', { page })}</Text>
      <Button tone="neutral" onClick={onNext} disabled={!hasNext || isFetching} sx={actionStyle}>{t('backupsPage.next')}</Button>
    </Stack>
  );
}
