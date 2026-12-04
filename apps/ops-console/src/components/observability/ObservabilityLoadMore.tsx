import { useTranslation } from 'react-i18next';
import { Button, Stack, Text } from '@regent/ui-shared';

export interface ObservabilityLoadMoreProps {
  summary: string;
  hasNext: boolean;
  isFetching: boolean;
  isMobile: boolean;
  onLoadMore: () => void;
}

export function ObservabilityLoadMore({ summary, hasNext, isFetching, isMobile, onLoadMore }: ObservabilityLoadMoreProps) {
  const { t } = useTranslation();
  return <Stack direction={isMobile ? 'column' : 'row'} spacing={1} wrap alignItems={isMobile ? 'stretch' : 'center'} sx={{ justifyContent: 'space-between' }}>
    <Text variant="caption">{summary}</Text>
    {hasNext ? <Button tone="neutral" onClick={onLoadMore} loading={isFetching}
      sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.loadMore')}</Button> : null}
  </Stack>;
}
