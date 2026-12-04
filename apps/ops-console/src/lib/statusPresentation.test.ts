import { describe, expect, it } from 'vitest';
import { isStatusStale, platformStatusTone, statusFreshness } from './statusPresentation';

const now = Date.parse('2026-11-27T12:00:00Z');

describe('status presentation', () => {
  it.each([
    ['Operational', 'success'],
    ['Degraded', 'warning'],
    ['Unknown', 'warning'],
    ['MajorOutage', 'error'],
    ['Down', 'error']
  ] as const)('maps %s to %s', (status, tone) => {
    expect(platformStatusTone(status, { snapshotAt: '2026-11-27T11:59:30Z', now })).toBe(tone);
  });

  it('lets stale freshness override a healthy backend status', () => {
    expect(platformStatusTone('Operational', { stale: true })).toBe('warning');
    expect(platformStatusTone('MajorOutage', { snapshotAt: '2026-11-27T11:00:00Z', now })).toBe('warning');
    expect(platformStatusTone('Operational', { snapshotAt: null, now })).toBe('warning');
  });

  it('uses the oldest real component check rather than response generation time', () => {
    const status = {
      snapshot_at: '2026-11-27T11:00:00Z',
      last_refreshed_at: '2026-11-27T11:59:59Z',
      generated_at: '2026-11-27T12:00:00Z',
      checked_at: null
    };
    expect(isStatusStale(status, now)).toBe(true);
    expect(statusFreshness(status, now)).toEqual({
      snapshotAt: '2026-11-27T11:00:00Z',
      lastRefreshedAt: '2026-11-27T11:59:59Z',
      generatedAt: '2026-11-27T12:00:00Z',
      stale: true
    });
  });

  it.each(['invalid', '2026-11-27T12:00:01Z'])('treats invalid or future checks as stale: %s', checkedAt => {
    expect(isStatusStale({ snapshot_at: checkedAt, last_refreshed_at: null, generated_at: '2026-11-27T12:00:00Z' }, now)).toBe(true);
    expect(platformStatusTone('Operational', { snapshotAt: checkedAt, now })).toBe('warning');
  });

  it('treats missing checks as unknown and stale', () => {
    expect(isStatusStale({ snapshot_at: null, last_refreshed_at: null, generated_at: '2026-11-27T12:00:00Z' }, now)).toBe(true);
  });
});
