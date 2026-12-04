import './lib/i18n';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClientProvider } from '@tanstack/react-query';
import { AppThemeProvider, startBrowserTelemetry } from '@regent/ui-shared';
import { App } from './App';
import { AppErrorBoundary } from './components/AppErrorBoundary';
import { createOpsQueryClient } from './lib/queryClient';

startBrowserTelemetry({
  endpoint: import.meta.env.VITE_TELEMETRY_ENDPOINT || '/telemetry/browser',
  serviceName: import.meta.env.VITE_TELEMETRY_SERVICE || 'ops-console',
  sampleRate: Number(import.meta.env.VITE_TELEMETRY_SAMPLE_RATE ?? 1),
  release: import.meta.env.VITE_RELEASE
});

const queryClient = createOpsQueryClient();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AppThemeProvider appKind="ops"><AppErrorBoundary><App /></AppErrorBoundary></AppThemeProvider>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>
);
