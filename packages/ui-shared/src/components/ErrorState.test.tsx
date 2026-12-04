import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { ErrorState } from './ErrorState';

describe('ErrorState', () => {
  it('replaces sensitive 403 details with non-sensitive permission guidance', () => {
    render(<ErrorState status={403} message="Forbidden: tenant internal resource identifier" />);
    expect(screen.getByText('Permission denied')).toBeInTheDocument();
    expect(screen.getByText('You do not have access to this resource.')).toBeInTheDocument();
    expect(screen.queryByText(/tenant internal resource identifier/)).not.toBeInTheDocument();
  });

  it('preserves ordinary messages and retry behavior', () => {
    const retry = vi.fn();
    render(<ErrorState message="Service unavailable" onRetry={retry} />);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(retry).toHaveBeenCalledOnce();
    expect(screen.getByText('Service unavailable')).toBeInTheDocument();
  });

  it('uses the explicit permission flag and localized labels instead of English message matching', () => {
    const retry = vi.fn();
    render(
      <ErrorState
        message="Forbidden internal detail"
        permissionDenied
        title="无访问权限"
        retryLabel="重试"
        onRetry={retry}
      />
    );

    expect(screen.getByText('无访问权限')).toBeInTheDocument();
    expect(screen.queryByText(/Forbidden internal detail/)).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: '重试' }));
    expect(retry).toHaveBeenCalledOnce();
  });

  it('does not infer permission denial from English error copy alone', () => {
    render(<ErrorState message="Forbidden internal detail" />);
    expect(screen.getByText('Forbidden internal detail')).toBeInTheDocument();
  });

  it('keeps HTTP 403 authoritative when an explicit false flag is supplied', () => {
    render(<ErrorState status={403} permissionDenied={false} message="Forbidden internal detail" />);
    expect(screen.getByText('Permission denied')).toBeInTheDocument();
    expect(screen.queryByText(/Forbidden internal detail/)).not.toBeInTheDocument();
  });
});
