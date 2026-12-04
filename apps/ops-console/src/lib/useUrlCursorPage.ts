import { useSearchParams } from 'react-router-dom';

const cursorKey = 'cursor';
const previousKey = 'previous';
const pageKey = 'page';

export function clearCursorPage(params: URLSearchParams) {
  params.delete(cursorKey);
  params.delete(previousKey);
  params.set(pageKey, '1');
}

export function useUrlCursorPage() {
  const [params, setParams] = useSearchParams();
  const previousCursors = params.getAll(previousKey);
  const page = previousCursors.length + 1;
  const cursor = params.get(cursorKey) || undefined;

  const nextPage = (nextCursor: string | null) => {
    if (!nextCursor) return;
    const next = new URLSearchParams(params);
    next.append(previousKey, cursor ?? '');
    next.set(cursorKey, nextCursor);
    next.set(pageKey, String(page + 1));
    setParams(next, { replace: true });
  };

  const previousPage = () => {
    if (previousCursors.length === 0) return;
    const next = new URLSearchParams(params);
    const prior = next.getAll(previousKey).at(-1) ?? '';
    next.delete(previousKey);
    previousCursors.slice(0, -1).forEach(value => next.append(previousKey, value));
    if (prior) next.set(cursorKey, prior);
    else next.delete(cursorKey);
    next.set(pageKey, String(Math.max(1, page - 1)));
    setParams(next, { replace: true });
  };

  return { page, cursor, nextPage, previousPage, hasPrevious: previousCursors.length > 0 };
}
