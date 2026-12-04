import { fireEvent, render, screen } from '@testing-library/react';
import { beforeAll, describe, expect, it, vi } from 'vitest';
import { AppThemeProvider } from '../theme/AppThemeProvider';
import { WorkspaceShell, type WorkspaceShellProps } from './WorkspaceShell';

beforeAll(() => {
  Object.defineProperty(window, 'matchMedia', {
    writable: true,
    value: vi.fn().mockImplementation((query: string) => ({
      matches: false,
      media: query,
      onchange: null,
      addListener: vi.fn(),
      removeListener: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      dispatchEvent: vi.fn()
    }))
  });
});

const props: WorkspaceShellProps = {
  brand: 'Regent Agent',
  navigation: [{ key: 'main', items: [{ key: 'overview', label: 'Overview', path: '/overview' }] }],
  currentPath: '/overview',
  onNavigate: vi.fn(),
  navigationLabel: 'Primary navigation',
  openNavigationLabel: 'Open navigation',
  closeNavigationLabel: 'Close navigation',
  skipNavigationLabel: 'Skip to content'
};

describe('WorkspaceShell', () => {
  it('moves keyboard focus to the main landmark from the skip link', () => {
    render(
      <AppThemeProvider>
        <WorkspaceShell {...props}>
          <h1>Overview</h1>
        </WorkspaceShell>
      </AppThemeProvider>
    );

    const main = screen.getByRole('main');
    expect(main).toHaveAttribute('tabindex', '-1');
    fireEvent.click(screen.getByRole('link', { name: 'Skip to content' }));
    expect(main).toHaveFocus();
  });
});
