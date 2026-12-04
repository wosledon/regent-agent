import type { ChipTone } from '@regent/ui-shared';

export const statusStaleAfterMs = 2 * 60_000;

export interface StatusFreshness {
  snapshot_at: string | null;
  checked_at?: string | null;
  last_refreshed_at: string | null;
  generated_at: string;
}

export function healthCheckTimestamp(status: StatusFreshness): string | null {
  return status.snapshot_at ?? status.checked_at ?? null;
}

export function isStatusStale(status: StatusFreshness, now = Date.now()): boolean {
  const checkedAt = healthCheckTimestamp(status);
  if (!checkedAt) return true;
  const timestamp = Date.parse(checkedAt);
  return !Number.isFinite(timestamp) || timestamp > now || now - timestamp > statusStaleAfterMs;
}

export function platformStatusTone(
  status: string,
  options: { stale?: boolean; snapshotAt?: string | null; now?: number } = {}
): ChipTone {
  if (options.stale || (options.snapshotAt !== undefined && !options.snapshotAt)) return 'warning';
  if (options.snapshotAt) {
    const timestamp = Date.parse(options.snapshotAt);
    const now = options.now ?? Date.now();
    if (!Number.isFinite(timestamp) || timestamp > now || now - timestamp > statusStaleAfterMs) return 'warning';
  }
  if (status === 'Operational') return 'success';
  if (status === 'MajorOutage' || status === 'Down') return 'error';
  return 'warning';
}

export function statusFreshness(status: StatusFreshness, now = Date.now()) {
  const snapshotAt = healthCheckTimestamp(status);
  return {
    snapshotAt,
    lastRefreshedAt: status.last_refreshed_at,
    generatedAt: status.generated_at,
    stale: isStatusStale(status, now)
  };
}
