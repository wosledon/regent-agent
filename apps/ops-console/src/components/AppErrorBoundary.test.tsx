import { fireEvent, render, screen } from '@testing-library/react';
import { AppThemeProvider } from '@regent/ui-shared';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AppErrorBoundary } from './AppErrorBoundary';
import i18n from '../lib/i18n';

let shouldThrow = true;

function UnstableRoute() {
  if (shouldThrow) throw new Error('private route failure with stack detail');
  return <p>Route recovered</p>;
}

function renderBoundary() {
  return render(<AppThemeProvider><AppErrorBoundary><UnstableRoute /></AppErrorBoundary></AppThemeProvider>);
}

beforeEach(async () => {
  shouldThrow = true;
  vi.spyOn(console, 'error').mockImplementation(() => undefined);
  await i18n.changeLanguage('en-US');
});

afterEach(async () => {
  vi.restoreAllMocks();
  await i18n.changeLanguage('en-US');
});

describe('AppErrorBoundary', () => {
  it('shows safe localized copy and retries without exposing error details', async () => {
    renderBoundary();

    expect(await screen.findByText('The application cannot continue')).toBeInTheDocument();
    expect(screen.getByText('Something unexpected happened. Try again; if the problem continues, reload the page.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reload page' })).toBeInTheDocument();
    expect(screen.queryByText(/private route failure/)).not.toBeInTheDocument();

    shouldThrow = false;
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('Route recovered')).toBeInTheDocument();
  });

  it('localizes the fallback in zh-CN', async () => {
    await i18n.changeLanguage('zh-CN');
    renderBoundary();

    expect(await screen.findByText('应用无法继续')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '重新加载页面' })).toBeInTheDocument();
    expect(screen.queryByText(/private route failure/)).not.toBeInTheDocument();
  });
});
