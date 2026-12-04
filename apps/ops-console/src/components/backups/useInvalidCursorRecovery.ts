import { useCallback, useEffect, useState } from 'react';
import { isInvalidCursorError } from '../../lib/errorMessages';

interface UseInvalidCursorRecoveryInput {
  cursor?: string;
  error: unknown;
  reset: () => void;
  refetchFirstPage: () => Promise<unknown>;
}

export interface InvalidCursorRecovery {
  snapshotExpired: boolean;
  clearSnapshotExpired: () => void;
}

export function useInvalidCursorRecovery({ cursor, error, reset, refetchFirstPage }: UseInvalidCursorRecoveryInput): InvalidCursorRecovery {
  const [snapshotExpired, setSnapshotExpired] = useState(false);
  const [recovering, setRecovering] = useState(false);

  useEffect(() => {
    if (!cursor || recovering || !isInvalidCursorError(error)) return;
    const timeout = window.setTimeout(() => {
      setSnapshotExpired(false);
      setRecovering(true);
      reset();
    }, 0);
    return () => window.clearTimeout(timeout);
  }, [cursor, error, recovering, reset]);

  useEffect(() => {
    if (!recovering || cursor !== undefined) return;
    let active = true;
    void refetchFirstPage().then(
      () => {
        if (!active) return;
        setSnapshotExpired(true);
        setRecovering(false);
      },
      () => {
        if (active) setRecovering(false);
      }
    );
    return () => { active = false; };
  }, [cursor, recovering, refetchFirstPage]);

  const clearSnapshotExpired = useCallback(() => setSnapshotExpired(false), []);
  return { snapshotExpired, clearSnapshotExpired };
}
