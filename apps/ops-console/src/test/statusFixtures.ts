import type { PlatformIncident, PublicPlatformStatusDto } from '../lib/api';

export function statusTimestamp(offsetSeconds = 0): string {
  return new Date(Date.now() + offsetSeconds * 1000).toISOString();
}

export function platformIncident(overrides: Partial<PlatformIncident> = {}): PlatformIncident {
  const now = statusTimestamp();
  return {
    id: 'incident-1',
    title: 'Degraded API',
    severity: 'SEV3',
    status: 'Open',
    message: 'Investigating elevated latency',
    public_impact: 'API requests may be slower.',
    commander: 'Commander One',
    owner: 'SRE',
    startedAt: statusTimestamp(-300),
    acknowledged_at: null,
    acknowledged_by: null,
    resolvedAt: null,
    resolution: null,
    evidence_refs: [],
    postmortem_ref: null,
    revision: 1,
    timeline: [{
      at: now,
      actor: 'operator-1',
      action: 'created',
      message: 'Investigating elevated latency',
      request_id: 'request-1',
      evidence_refs: []
    }],
    ...overrides
  };
}

export function publicStatus(overrides: Partial<PublicPlatformStatusDto> = {}): PublicPlatformStatusDto {
  return {
    overall_status: 'Operational',
    snapshot_at: statusTimestamp(-15),
    last_refreshed_at: statusTimestamp(-5),
    generated_at: statusTimestamp(),
    checked_at: statusTimestamp(-15),
    components: [],
    incidents: [],
    ...overrides
  };
}
