import { useCallback, useState } from 'react';

export interface CursorPage {
  cursor?: string;
  page: number;
  hasPrevious: boolean;
  nextPage: (cursor: string | null) => void;
  previousPage: () => void;
  reset: () => void;
}

export function useCursorPage(): CursorPage {
  const [cursor, setCursor] = useState<string>();
  const [previousCursors, setPreviousCursors] = useState<string[]>([]);
  const reset = useCallback(() => {
    setCursor(undefined);
    setPreviousCursors([]);
  }, []);

  return {
    cursor,
    page: previousCursors.length + 1,
    hasPrevious: previousCursors.length > 0,
    nextPage: nextCursor => {
      if (!nextCursor) return;
      setPreviousCursors(current => [...current, cursor ?? '']);
      setCursor(nextCursor);
    },
    previousPage: () => {
      if (!previousCursors.length) return;
      const prior = previousCursors.at(-1) ?? '';
      setPreviousCursors(current => current.slice(0, -1));
      setCursor(prior || undefined);
    },
    reset
  };
}
