import { describe, expect, it } from 'vitest';
import {
  evaluationStatus, isActiveSilence, sloRequestFromDraft,
  validateSloDraft
} from './observabilityPresentation';
import { alertRecord, evaluationSnapshot, sloDefinitionPage } from '../test/observabilityFixtures';

describe('observability presentation', () => {
  it('validates SLO dimensions and sends expectedVersion only for edits', () => {
    const draft = {
      name: ' api ', metric: ' api.success ', target: '0.99', windowDays: '30', minimumSampleCount: '5',
      dimension: 'TenantService' as const, tenantId: ' tenant-a ', serviceName: ' api '
    };
    expect(validateSloDraft(draft)).toEqual({});
    expect(sloRequestFromDraft(draft)).toEqual({
      name: 'api', metric: 'api.success', target: 0.99, windowDays: 30, minimumSampleCount: 5,
      dimension: 'TenantService', tenantId: 'tenant-a', serviceName: 'api'
    });
    expect(sloRequestFromDraft(draft, sloDefinitionPage().items[0])).toHaveProperty('expectedVersion', 3);
    expect(validateSloDraft({ ...draft, tenantId: ' ' })).toHaveProperty('tenantId', 'tenantRequired');
  });

  it('treats nullable evaluation values as unknown rather than failed', () => {
    const evaluation = evaluationSnapshot().items[0];
    expect(evaluationStatus(evaluation)).toBe('passed');
    expect(evaluationStatus({ ...evaluation, passed: false, status: 'Breaching' })).toBe('failed');
    expect(evaluationStatus({ ...evaluation, actual: null, passed: null, errorBudgetRemaining: null, status: 'Unknown' })).toBe('unknown');
  });

  it('recognizes only unrevoked, future silences as active', () => {
    const silence = { revokedAt: null, expiresAt: '2099-01-01T00:00:00Z' };
    expect(isActiveSilence(silence, Date.parse('2026-11-27T00:00:00Z'))).toBe(true);
    expect(isActiveSilence({ ...silence, expiresAt: '2020-01-01T00:00:00Z' }, Date.parse('2026-11-27T00:00:00Z'))).toBe(false);
    expect(isActiveSilence({ ...silence, revokedAt: '2026-11-27T00:00:00Z' }, Date.parse('2026-11-27T00:00:00Z'))).toBe(false);
    expect(alertRecord().status).toBe('Firing');
  });
});
