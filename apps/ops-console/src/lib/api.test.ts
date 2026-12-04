import { afterEach, describe, expect, it, vi } from 'vitest';
import { DEFAULT_REQUEST_TIMEOUT_MS } from '@regent/ui-shared';
import { api, ApiError, createWriteIntent, getApiErrorRequestId, OPS_UNAUTHORIZED_EVENT, type BackupProfile, type RestoreJob, type WriteOptions } from './api';

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

let randomValue = 0;

function incidentRequest(message = 'First message') {
  return {
    title: 'Same incident', message, public_impact: 'Public impact', severity: 'SEV3',
    commander: 'Incident Commander', owner: 'SRE'
  };
}

function backupProfile(overrides: Partial<BackupProfile> = {}): BackupProfile {
  return {
    id: 'profile-1', deploymentId: 'deployment-1', enabled: true, components: 'postgres', retentionDays: 7,
    postgresFull: true, postgresPitr: false, rustFs: false, keyVault: false, offsite: false, restoreDrills: false,
    schedule: 'daily', targetRef: '', version: 1,
    ...overrides
  };
}

function secureRandomValues<T extends ArrayBufferView | null>(array: T): T {
  if (array instanceof Uint8Array) {
    randomValue += 1;
    array.fill(randomValue);
  }
  return array;
}

function abortableFetch() {
  return vi.fn((_input: RequestInfo | URL, init?: RequestInit) => new Promise<Response>((_resolve, reject) => {
    const signal = init?.signal;
    if (!signal) {
      reject(new Error('Missing request signal.'));
      return;
    }
    if (signal.aborted) {
      reject(signal.reason);
      return;
    }
    signal.addEventListener('abort', () => reject(signal.reason), { once: true });
  }));
}

describe('Operations API transport', () => {
  it('keeps public and credentialed status contracts separate and preserves nullable component metadata', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const publicPayload = { overall_status: 'Operational', incidents: [] };
    const operationalPayload = {
      ...publicPayload,
      deployment_profile: {
        deployment_id: null, environment: 'production', build_version: null,
        operations_storage: 'json_files', read_at: '2026-11-27T12:00:00Z'
      },
      components: [{ name: 'api', status: 'Unknown', latencyMs: null, checkedAt: null, message: '' }]
    };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify(publicPayload), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(operationalPayload), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.status()).resolves.toEqual(publicPayload);
    await expect(api.operationalStatus()).resolves.toEqual(operationalPayload);
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(['/public-status', '/ops/status']);
    expect(fetchMock.mock.calls.map(([, init]) => init?.credentials)).toEqual(['omit', 'include']);
  });

  it('requests the newest alert page with a bounded limit', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ items: [] }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    await api.alerts({ limit: 100, sort: 'updatedAt', direction: 'desc' });
    expect(fetchMock.mock.calls[0][0]).toBe('/ops/observability/alerts?sort=updatedAt&direction=desc&limit=100');
  });

  const signalPreservingWrites: Array<{
    name: string;
    call: (options: WriteOptions) => Promise<unknown>;
    path: string;
    body: unknown;
    expectedIfMatch: string;
  }> = [
    {
      name: 'runBackup',
      call: options => api.runBackup('profile-1', options),
      path: '/ops/backups/run',
      body: { profileId: 'profile-1' },
      expectedIfMatch: '"7"'
    },
    {
      name: 'requestRestore',
      call: options => api.requestRestore(['backup-1'], 'Tenant', 'tenant-1', options),
      path: '/ops/restores',
      body: { backupIds: ['backup-1'], scope: 'Tenant', tenantId: 'tenant-1' },
      expectedIfMatch: '"7"'
    },
    {
      name: 'approveRestore',
      call: options => api.approveRestore('restore-1', 'Verified', 'evidence://restore-1', 'isolated-manifest', options),
      path: '/ops/restores/restore-1/approve',
      body: { resolution: 'Verified', evidenceRef: 'evidence://restore-1', verificationMode: 'isolated-manifest' },
      expectedIfMatch: '"7"'
    },
    {
      name: 'saveBackupProfile',
      call: options => api.saveBackupProfile(
        backupProfile({ components: 'rustfs', postgresFull: false, rustFs: true, version: 9 }), 9, 'Scenario change', options),
      path: '/ops/backup-profile',
      body: {
        profile: backupProfile({ components: 'rustfs', postgresFull: false, rustFs: true, version: 9 }),
        expectedVersion: 9,
        reason: 'Scenario change'
      },
      expectedIfMatch: '"9"'
    }
  ];

  it.each(signalPreservingWrites)('preserves explicit write options and signal for $name', async ({ call, path, body, expectedIfMatch }) => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const caller = new AbortController();
    const reason = new Error('caller cancelled');
    const fetchMock = vi.fn((_input: RequestInfo | URL, init?: RequestInit) => {
      caller.abort(reason);
      const signal = init?.signal;
      return signal?.aborted
        ? Promise.reject(signal.reason)
        : Promise.reject(new Error('Caller signal was not propagated.'));
    });
    vi.stubGlobal('fetch', fetchMock);
    const options: WriteOptions = { idempotencyKey: 'explicit-intent', ifMatch: '"7"', signal: caller.signal };

    await expect(call(options)).rejects.toBe(reason);

    const [url, init] = fetchMock.mock.calls[0];
    const headers = new Headers(init?.headers);
    expect(url).toBe(path);
    expect(JSON.parse(init?.body as string)).toEqual(body);
    expect(headers.get('Idempotency-Key')).toBe('explicit-intent');
    expect(headers.get('If-Match')).toBe(expectedIfMatch);
  });

  it('bootstraps and logs in through fetch without crypto.randomUUID', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ display_name: 'Demo Operator' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ email: 'operator@example.test', display_name: 'Demo Operator' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.login();
    await api.me();

    expect(fetchMock.mock.calls[0][0]).toBe('/auth/dev-login');
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/auth/me');
    expect(new Headers(fetchMock.mock.calls[1][1].headers).get('X-Request-Id')).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('prefers the response request id without exposing backend exception text', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({
      error: { code: 'INTERNAL_ERROR', message: 'private backend detail' },
      request_id: 'body-request'
    }), { status: 503, headers: { 'Content-Type': 'application/json', 'X-Request-Id': ' header-request ' } })));

    const error = await api.login().catch((cause: unknown) => cause);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: 503,
      code: 'INTERNAL_ERROR',
      requestId: 'header-request',
      message: 'Request failed: 503'
    });
    expect(getApiErrorRequestId(error)).toBe('header-request');
    expect((error as Error).message).not.toContain('private backend detail');
  });

  it('falls back to the error body request id and safely ignores malformed values', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({
      error: { code: 'INVALID_REQUEST', message: 'private backend detail' },
      request_id: ' body-request '
    }), { status: 400, headers: { 'Content-Type': 'application/json', 'X-Request-Id': ' ' } })));

    const error = await api.login().catch((cause: unknown) => cause);
    expect(error).toMatchObject({ status: 400, code: 'INVALID_REQUEST', requestId: 'body-request' });
    expect(getApiErrorRequestId(error)).toBe('body-request');
    expect(getApiErrorRequestId({ requestId: 42 })).toBeNull();
    expect(getApiErrorRequestId(null)).toBeNull();
    expect(getApiErrorRequestId(new Error('private backend detail'))).toBeNull();
  });

  it('maps request timeouts to ApiError status 0 and TIMEOUT', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = abortableFetch();
    vi.stubGlobal('fetch', fetchMock);

    const pending = api.me();
    const rejection = expect(pending).rejects.toMatchObject({ status: 0, code: 'TIMEOUT' });
    const signal = fetchMock.mock.calls[0][1]?.signal;
    expect(signal).toBeInstanceOf(AbortSignal);

    await vi.advanceTimersByTimeAsync(DEFAULT_REQUEST_TIMEOUT_MS);
    await rejection;

    expect(signal?.aborted).toBe(true);
  });

  it('creates fresh idempotency keys for identical deliberate actions', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.refreshStatus();
    await api.refreshStatus();
    await api.createIncident(incidentRequest());
    await api.createIncident(incidentRequest());

    const keys = fetchMock.mock.calls.map(([, init]) => new Headers(init?.headers).get('Idempotency-Key'));
    expect(keys[0]).toMatch(/^[0-9a-f-]{36}$/);
    expect(keys[1]).not.toBe(keys[0]);
    expect(keys[3]).not.toBe(keys[2]);
  });

  it('reuses an explicit write intent key for retries of the same logical action', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const intent = createWriteIntent();

    await api.createIncident(incidentRequest(), { idempotencyKey: intent.idempotencyKey });
    await api.createIncident(incidentRequest(), { idempotencyKey: intent.idempotencyKey });

    const keys = fetchMock.mock.calls.map(([, init]) => new Headers(init?.headers).get('Idempotency-Key'));
    expect(keys).toEqual([intent.idempotencyKey, intent.idempotencyKey]);
  });

  it('makes a changed payload detectable when a caller reuses an intent key', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const intent = createWriteIntent();

    await api.createIncident(incidentRequest(), { idempotencyKey: intent.idempotencyKey });
    await api.createIncident(incidentRequest('Changed message'), { idempotencyKey: intent.idempotencyKey });

    const [first, second] = fetchMock.mock.calls;
    expect(new Headers(first[1]?.headers).get('Idempotency-Key')).toBe(intent.idempotencyKey);
    expect(new Headers(second[1]?.headers).get('Idempotency-Key')).toBe(intent.idempotencyKey);
    expect(second[1]?.body).not.toBe(first[1]?.body);
  });

  it('does not share generated write intent keys across operators', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const firstOperatorIntent = createWriteIntent();
    const secondOperatorIntent = createWriteIntent();

    await api.refreshStatus({ idempotencyKey: firstOperatorIntent.idempotencyKey });
    await api.refreshStatus({ idempotencyKey: secondOperatorIntent.idempotencyKey });

    const keys = fetchMock.mock.calls.map(([, init]) => new Headers(init?.headers).get('Idempotency-Key'));
    expect(keys).toEqual([firstOperatorIntent.idempotencyKey, secondOperatorIntent.idempotencyKey]);
    expect(keys[0]).not.toBe(keys[1]);
  });

  it('extracts If-Match from versioned bodies and falls back to the wildcard', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.setTenantStatus('tenant-if-match', 'Active', 'Maintenance', 3);
    await api.saveBackupProfile(backupProfile({ id: 'profile-if-match', version: 9 }), 9, 'Versioned profile change');
    await api.setTenantStatus('tenant-wildcard', 'Active', 'Maintenance', undefined as unknown as number);

    const tenantHeaders = new Headers(fetchMock.mock.calls[0][1]?.headers);
    const versionedHeaders = new Headers(fetchMock.mock.calls[1][1]?.headers);
    const fallbackHeaders = new Headers(fetchMock.mock.calls[2][1]?.headers);
    expect(JSON.parse(fetchMock.mock.calls[0][1]?.body as string)).toEqual({ status: 'Active', reason: 'Maintenance', version: 3 });
    expect(JSON.parse(fetchMock.mock.calls[1][1]?.body as string)).toEqual({
      profile: backupProfile({ id: 'profile-if-match', version: 9 }),
      expectedVersion: 9,
      reason: 'Versioned profile change'
    });
    expect(tenantHeaders.get('If-Match')).toBe('"3"');
    expect(fallbackHeaders.get('If-Match')).toBe('*');
    expect(versionedHeaders.get('If-Match')).toBe('"9"');
  });

  it('cleans up request timers and caller listeners when header preparation fails', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const initialTimerCount = vi.getTimerCount();
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
    const caller = new AbortController();
    const addListener = vi.spyOn(caller.signal, 'addEventListener');
    const removeListener = vi.spyOn(caller.signal, 'removeEventListener');
    const invalidHeader = {
      toString() { throw new Error('invalid header value'); }
    };

    await expect(api.resolveAlert('alert-1', 'Recovered', { idempotencyKey: invalidHeader as unknown as string, signal: caller.signal }))
      .rejects.toThrow('invalid header value');

    expect(fetchMock).not.toHaveBeenCalled();
    expect(addListener).toHaveBeenCalledWith('abort', expect.any(Function), { once: true });
    expect(removeListener).toHaveBeenCalledWith('abort', expect.any(Function));
    expect(vi.getTimerCount()).toBe(initialTimerCount);
  });

  it('keeps restore and alert authority on the authenticated server session', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ id: 'restore' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ id: 'restore' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ id: 'silence' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.requestRestore(['backup-1'], 'Tenant', 'tenant-1');
    await api.approveRestore('restore', 'Verified in isolation', 'evidence://restore', 'isolated-manifest');
    await api.acknowledgeAlert('alert-1');
    await api.resolveAlert('alert-1', 'Recovered and verified by SRE');
    await api.silenceAlert('fingerprint-1', 'Maintenance', 60);

    const requestBody = JSON.parse(fetchMock.mock.calls[0][1].body as string) as unknown;
    const approvalBody = JSON.parse(fetchMock.mock.calls[1][1].body as string) as unknown;
    const resolutionBody = JSON.parse(fetchMock.mock.calls[3][1].body as string) as unknown;
    const silenceBody = JSON.parse(fetchMock.mock.calls[4][1].body as string) as unknown;
    const resolutionHeaders = new Headers(fetchMock.mock.calls[3][1].headers);
    expect(requestBody).toEqual({ backupIds: ['backup-1'], scope: 'Tenant', tenantId: 'tenant-1' });
    expect(approvalBody).toEqual({ resolution: 'Verified in isolation', evidenceRef: 'evidence://restore', verificationMode: 'isolated-manifest' });
    expect(fetchMock.mock.calls[2][1].body).toBeUndefined();
    expect(resolutionBody).toEqual({ resolution: 'Recovered and verified by SRE' });
    expect(resolutionHeaders.get('X-Resolution')).toBeNull();
    expect(silenceBody).toEqual({ fingerprint: 'fingerprint-1', reason: 'Maintenance', minutes: 60 });
  });

  it('dispatches the centralized 401 event', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 401 })));
    const listener = vi.fn();
    window.addEventListener(OPS_UNAUTHORIZED_EVENT, listener);

    await expect(api.me()).rejects.toThrow('401');
    expect(listener).toHaveBeenCalledOnce();
    window.removeEventListener(OPS_UNAUTHORIZED_EVENT, listener);
  });

  it('keeps request-scoped 403 local without dispatching global sign-out', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({
      error: { code: 'FORBIDDEN' }, request_id: 'request-403'
    }), { status: 403, headers: { 'Content-Type': 'application/json' } })));
    const listener = vi.fn();
    window.addEventListener(OPS_UNAUTHORIZED_EVENT, listener);

    await expect(api.tenants()).rejects.toMatchObject({ status: 403, code: 'FORBIDDEN' });
    expect(listener).not.toHaveBeenCalled();
    window.removeEventListener(OPS_UNAUTHORIZED_EVENT, listener);
  });

  it('preserves typed list summaries and keyset cursors from the backend', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const tenantPage = {
      items: [], next_cursor: 'tenant-next', snapshot_at: '2026-11-27T10:00:00Z', matched_total: 3,
      summary: { active: 2, suspended: 1, totalEmployees: 10, totalRunners: 4 }
    };
    const grantPage = {
      items: [], next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: 5,
      summary: { pending: 1, active: 2, expired: 1, revoked: 1, total: 5 }
    };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify(tenantPage), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(grantPage), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.tenants({ cursor: 'tenant-cursor' })).resolves.toEqual(tenantPage);
    await expect(api.grants({ limit: 20 })).resolves.toEqual(grantPage);
    expect(fetchMock.mock.calls[0][0]).toBe('/ops/tenants?cursor=tenant-cursor');
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/support-grants?limit=20');
  });

  it('uses the pure profile validation endpoint without an idempotency key', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const result = { valid: false, issues: [{ code: 'PITR_WITHOUT_FULL', message: 'private detail', field: 'postgresPitr' }] };
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify(result), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const profile = backupProfile({ components: 'postgres_pitr', postgresFull: false, postgresPitr: true, retentionDays: 35, version: 2 });

    await expect(api.validateBackupProfile(profile)).resolves.toEqual(result);

    const [url, init] = fetchMock.mock.calls[0];
    const headers = new Headers(init?.headers);
    expect(url).toBe('/ops/backup-profile/validate');
    expect(JSON.parse(init?.body as string)).toEqual(profile);
    expect(headers.get('Idempotency-Key')).toBeNull();
  });

  it('scopes backup and restore pages by profile with bounded keyset queries', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const backupPage = { items: [], next_cursor: 'backup-next', snapshot_at: '2026-11-27T10:00:00Z', matched_total: 2, truncated: true };
    const restorePage = { items: [], next_cursor: null, snapshot_at: '2026-11-27T10:00:00Z', matched_total: 0, truncated: false };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify(backupPage), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(restorePage), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.backupJobs({ profile_id: 'profile-1', limit: 20, cursor: 'backup-cursor' })).resolves.toEqual(backupPage);
    await expect(api.restoreJobs({ profile_id: 'profile-1', limit: 20 })).resolves.toEqual(restorePage);
    expect(fetchMock.mock.calls[0][0]).toBe('/ops/backup-jobs?profile_id=profile-1&limit=20&cursor=backup-cursor');
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/restores?profile_id=profile-1&limit=20');
  });

  it('preserves nullable backup errors and always-emitted restore fields with manifest-only measurement contracts', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const backupJob = {
      id: 'backup-1', profileId: 'profile-1', backupSetId: 'set-1', snapshotAt: '2026-11-27T10:00:00Z',
      evidenceScope: 'offsite', targetRef: 'offsite://target', profileVersion: 9, component: 'offsite',
      scope: 'Deployment', tenantId: null, status: 'Blocked', startedAt: '2026-11-27T10:00:00Z', sha256: '', error: null
    };
    const coverage = {
      profileId: 'profile-1', enabled: true, status: 'unverified', enabledComponents: ['rustfs'],
      effectiveRpoMinutes: 5, effectiveRtoMinutes: null, rpoStatus: 'measured', rtoStatus: 'unverified',
      targetRpoMinutes: 15, targetRtoMinutes: 120, lastSuccessfulSnapshotAt: '2026-11-27T10:00:00Z',
      lastVerifiedFullRestoreAt: null, snapshotAt: '2026-11-27T10:01:00Z', componentRtoMinutes: null, evidenceScope: 'local',
      offsiteStatus: 'unverified', lastOffsiteVerifiedAt: null
    };
    const restore: RestoreJob = {
      id: 'restore-1', profileId: 'profile-1', backupIds: ['backup-1'], profileVersion: 9,
      profileComponents: ['rustfs'], backupComponents: ['rustfs'], scope: 'Full', tenantId: null,
      approvalRef: 'approval-1', requester: 'operator-2', approver: null, approvedAt: null, resolution: null,
      evidenceRef: null, evidenceSha256: null, verificationMode: 'isolated-manifest', measurementStatus: 'not_measured',
      approvalAttemptId: null, approvalRequestHash: '', reportSha256: null, status: 'PendingApproval',
      requestedAt: '2026-11-27T10:02:00Z', verifiedAt: null, rpoActualMinutes: null, rtoActualMinutes: null,
      reportRef: '', error: null
    };
    const restorePage = { items: [restore], next_cursor: null, snapshot_at: '2026-11-27T10:03:00Z', matched_total: 1, truncated: false };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify([backupJob]), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(coverage), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(restorePage), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.runBackup('profile-1')).resolves.toEqual([backupJob]);
    await expect(api.backupCoverage('profile-1')).resolves.toEqual(coverage);
    await expect(api.restoreJobs({ profile_id: 'profile-1' })).resolves.toEqual(restorePage);
  });

  it('omits tenantId for Full restore requests', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ id: 'restore-1' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.requestRestore(['backup-1'], 'Full', 'must-not-be-sent');

    expect(JSON.parse(fetchMock.mock.calls[0][1]?.body as string)).toEqual({ backupIds: ['backup-1'], scope: 'Full' });
  });

  it('consumes paged incident, SLO, evaluation, alert and silence contracts', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const page = { items: [], next_cursor: 'next', snapshot_at: '2026-11-27T10:00:00Z', matched_total: 1, truncated: true };
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify(page), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.incidents({ limit: 20, cursor: 'incident-cursor' })).resolves.toEqual(page);
    await expect(api.listSlos({ limit: 20, sort: 'name', direction: 'asc' })).resolves.toEqual(page);
    await expect(api.evaluateSlos({ limit: 20, status: 'Unknown' })).resolves.toEqual(page);
    await expect(api.alerts({ limit: 20, status: 'Resolved' })).resolves.toEqual(page);
    await expect(api.silences({ limit: 20, status: 'Active' })).resolves.toEqual(page);

    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual([
      '/ops/incidents?limit=20&cursor=incident-cursor',
      '/ops/observability/slos?sort=name&direction=asc&limit=20',
      '/ops/observability/evaluation?status=Unknown&limit=20',
      '/ops/observability/alerts?status=Resolved&limit=20',
      '/ops/observability/silences?status=Active&limit=20'
    ]);
  });

  it('queries and reads the snake_case audit contract with normalized filters', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const summary = {
      id: 'audit-1',
      operator_id: 'operator-42',
      action: 'tenant.status_changed',
      target: 'tenant-a',
      tenant_id: 'tenant-a',
      created_at: '2026-11-27T10:00:00Z',
      request_id: 'request-1',
      before_status: 'Active',
      after_status: 'Suspended',
      reason_recorded: true
    };
    const page = {
      items: [summary],
      next_cursor: 'audit-next',
      snapshot_at: '2026-11-27T10:01:00Z',
      matched_total: 2,
      truncated: true
    };
    const detail = {
      ...summary,
      schema_version: 1,
      reason_sha256: 'a'.repeat(64),
      evidence: { kind: 'tenant', tenant_id: 'tenant-a', state_kind: 'tenant' }
    };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify(page), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify(detail), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.audit({
      operator: ' operator-42 ',
      action: ' tenant.status_changed ',
      target: ' tenant-a ',
      requestId: ' request-1 ',
      tenantId: ' tenant-a ',
      from: ' 2026-11-01T00:00:00Z ',
      to: ' 2026-12-01T00:00:00Z ',
      sort: 'createdat',
      direction: 'DESC',
      limit: 25,
      cursor: ' audit-cursor '
    })).resolves.toEqual(page);
    await expect(api.auditDetail('audit/1')).resolves.toEqual(detail);

    const listUrl = new URL(fetchMock.mock.calls[0][0] as string, 'https://ops.test');
    expect(listUrl.pathname).toBe('/ops/audit');
    expect(Object.fromEntries(listUrl.searchParams)).toEqual({
      operator: 'operator-42',
      action: 'tenant.status_changed',
      target: 'tenant-a',
      requestId: 'request-1',
      tenantId: 'tenant-a',
      from: '2026-11-01T00:00:00Z',
      to: '2026-12-01T00:00:00Z',
      sort: 'createdAt',
      direction: 'desc',
      limit: '25',
      cursor: 'audit-cursor'
    });
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/audit/audit%2F1');
    expect(new URL(fetchMock.mock.calls[1][0] as string, 'https://ops.test').pathname.startsWith('/ops/audit/')).toBe(true);
  });

  it.each([
    { name: 'audit list', call: (options?: { signal?: AbortSignal }) => api.audit({}, options) },
    { name: 'audit detail', call: (options?: { signal?: AbortSignal }) => api.auditDetail('audit-1', options) }
  ])('propagates caller cancellation to the $name request', async ({ call }) => {
    const fetchMock = abortableFetch();
    vi.stubGlobal('fetch', fetchMock);
    const caller = new AbortController();
    const reason = new Error('audit request cancelled');
    const pending = call({ signal: caller.signal });
    const rejection = expect(pending).rejects.toBe(reason);

    caller.abort(reason);
    await rejection;

    expect(fetchMock).toHaveBeenCalledOnce();
    expect(fetchMock.mock.calls[0][1]?.signal?.aborted).toBe(true);
  });

  it('sends expected SLO versions with strong If-Match and deletes by version', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const request = {
      name: 'api_availability', metric: 'api.success', target: 0.99, windowDays: 30,
      minimumSampleCount: 5, dimension: 'Global' as const, tenantId: null, serviceName: null, expectedVersion: 4
    };

    await api.saveSlo(request, { idempotencyKey: 'slo-intent' });
    await api.deleteSlo('api_availability', 4, { idempotencyKey: 'delete-intent' });

    const saveHeaders = new Headers(fetchMock.mock.calls[0][1]?.headers);
    const deleteHeaders = new Headers(fetchMock.mock.calls[1][1]?.headers);
    expect(JSON.parse(fetchMock.mock.calls[0][1]?.body as string)).toEqual(request);
    expect(saveHeaders.get('If-Match')).toBe('"4"');
    expect(saveHeaders.get('Idempotency-Key')).toBe('slo-intent');
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/observability/slos/api_availability');
    expect(fetchMock.mock.calls[1][1]?.method).toBe('DELETE');
    expect(deleteHeaders.get('If-Match')).toBe('"4"');
    expect(deleteHeaders.get('Idempotency-Key')).toBe('delete-intent');
  });

  it('sends complete incident publication and evidence-bound resolution bodies', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await api.createIncident(incidentRequest(), { idempotencyKey: 'create-intent' });
    await api.resolveIncident('incident-1', {
      resolution: 'Recovered', evidence_ref: 'evidence://incident-1', postmortem_ref: 'postmortem://incident-1'
    }, { idempotencyKey: 'resolve-intent' });

    expect(fetchMock.mock.calls[0][0]).toBe('/ops/incidents');
    expect(JSON.parse(fetchMock.mock.calls[0][1]?.body as string)).toEqual(incidentRequest());
    expect(fetchMock.mock.calls[1][0]).toBe('/ops/incidents/incident-1/resolve');
    expect(JSON.parse(fetchMock.mock.calls[1][1]?.body as string)).toEqual({
      resolution: 'Recovered', evidence_ref: 'evidence://incident-1', postmortem_ref: 'postmortem://incident-1'
    });
  });

  it('keeps 403 request-scoped without dispatching a global permission-denied event', async () => {
    vi.stubGlobal('crypto', { getRandomValues: secureRandomValues });
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 403 })));
    const permissionListener = vi.fn();
    const unauthorizedListener = vi.fn();
    window.addEventListener('regent:ops:permission-denied', permissionListener);
    window.addEventListener(OPS_UNAUTHORIZED_EVENT, unauthorizedListener);

    await expect(api.tenants()).rejects.toMatchObject({ status: 403, code: 'UNKNOWN' });
    expect(permissionListener).not.toHaveBeenCalled();
    expect(unauthorizedListener).not.toHaveBeenCalled();
    window.removeEventListener('regent:ops:permission-denied', permissionListener);
    window.removeEventListener(OPS_UNAUTHORIZED_EVENT, unauthorizedListener);
  });
});
