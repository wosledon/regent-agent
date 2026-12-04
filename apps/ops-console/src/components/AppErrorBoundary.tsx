import { Component, type PropsWithChildren } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, ContentContainer, ErrorState, Stack } from '@regent/ui-shared';

interface ErrorBoundaryState {
  hasError: boolean;
}

function AppErrorFallback({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation();
  return (
    <ContentContainer>
      <Stack spacing={2} sx={{ py: 6 }}>
        <ErrorState
          title={t('appError.title')}
          message={t('appError.description')}
          retryLabel={t('appError.retry')}
          onRetry={onRetry}
        />
        <Button tone="neutral" onClick={() => window.location.reload()}>{t('appError.reload')}</Button>
      </Stack>
    </ContentContainer>
  );
}

export class AppErrorBoundary extends Component<PropsWithChildren, ErrorBoundaryState> {
  state: ErrorBoundaryState = { hasError: false };

  static getDerivedStateFromError(): ErrorBoundaryState {
    return { hasError: true };
  }

  render() {
    return this.state.hasError
      ? <AppErrorFallback onRetry={() => this.setState({ hasError: false })} />
      : this.props.children;
  }
}
