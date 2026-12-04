import { createRequestScopedApi, createRequestSignal, createUuidV4, getActiveRequestSignal, trackBrowserApiOutcome } from '@regent/ui-shared';
import { normalizeOpsAuditQuery } from './queryKeys';

export const OPS_UNAUTHORIZED_EVENT = 'regent:ops:unauthorized';

export interface OperatorEmergencySession {
  expires_at: string;
  reason: string;
  approved_by: string[];
}

export interface OperatorSession {
  operator_id: string;
  email: string;
  display_name: string;
  role: string;
  auth_method: string;
  session_kind: string;
  roles: string[];
  can_write: boolean;
  can_read_audit: boolean;
  capabilities: string[];
  emergency: OperatorEmergencySession | null;
}

export interface RequestOptions {
  signal?: AbortSignal;
}

export interface WriteOptions extends RequestOptions {
  idempotencyKey?: string;
  ifMatch?: string;
}

export interface WriteIntent {
  readonly idempotencyKey: string;
}

export function createWriteIntent(): WriteIntent {
  return { idempotencyKey: createUuidV4() };
}

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    public readonly requestId: string | null = null
  ) {
    super(`Request failed: ${status}`);
  }
}

function nonBlankString(value: unknown): string | null {
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}

export function getApiErrorRequestId(error: unknown): string | null {
  if (typeof error !== 'object' || error === null || !('requestId' in error)) return null;
  return nonBlankString((error as { requestId?: unknown }).requestId);
}

export function isPermissionDenied(error: unknown): boolean {
  return typeof error === 'object' && error !== null && 'status' in error
    && (error as { status?: unknown }).status === 403;
}

export interface TenantAccount {
  id: string;
  name: string;
  status: string;
  employees: number;
  runnerCount: number;
  version: number;
  statusReason?: string | null;
  updatedAt: string;
}

export interface SupportGrant {
  id: string;
  tenantId: string;
  operatorId: string;
  scope: string;
  expiresAt: string;
  status: string;
  approvalRef?: string | null;
  approvedBy?: string | null;
  createdAt: string;
  approvedAt?: string | null;
  revokedAt?: string | null;
  revokedBy?: string | null;
}

export interface TenantDetail {
  account: TenantAccount;
  supportGrants: SupportGrant[];
  recentAuditEvents: OpsAuditSummary[];
}

export interface OpsListQuery {
  search?: string;
  status?: string;
  sort?: string;
  direction?: 'asc' | 'desc';
  limit?: number;
  cursor?: string;
}

export interface TenantListSummary {
  active: number;
  suspended: number;
  totalEmployees: number;
  totalRunners: number;
}

export interface GrantListSummary {
  pending: number;
  active: number;
  expired: number;
  revoked: number;
  total: number;
}

export interface PagedResult<T, TSummary = never> {
  items: T[];
  next_cursor: string | null;
  snapshot_at: string;
  matched_total: number;
  truncated?: boolean;
  summary?: TSummary;
}

export interface TenantPage extends PagedResult<TenantAccount, TenantListSummary> {
  summary: TenantListSummary;
}

export interface GrantPage extends PagedResult<SupportGrant, GrantListSummary> {
  summary: GrantListSummary;
}

export interface BackupProfile {
  id: string;
  deploymentId: string;
  enabled: boolean;
  components: string;
  retentionDays: number;
  postgresFull: boolean;
  postgresPitr: boolean;
  rustFs: boolean;
  keyVault: boolean;
  offsite: boolean;
  restoreDrills: boolean;
  schedule: string;
  targetRef: string;
  version: number;
}

export interface BackupProfileUpdateRequest {
  profile: BackupProfile;
  expectedVersion: number;
  reason: string;
}

export interface BackupProfileValidationIssue {
  code: string;
  message: string;
  field?: string | null;
}

export interface BackupProfileValidationResult {
  valid: boolean;
  issues: BackupProfileValidationIssue[];
}

export type CoverageStatus = 'measured' | 'missed' | 'unverified' | 'not_configured';
export type BackupEvidenceScope = 'local' | 'offsite';
export type BackupCoverageEvidenceScope = 'local' | 'local+offsite';
export type OffsiteStatus = 'not_configured' | 'unverified' | 'verified';

export interface BackupCoverage {
  profileId: string;
  enabled: boolean;
  status: string;
  enabledComponents: string[];
  lastSuccessfulAt?: string | null;
  targetRpoMinutes?: number | null;
  targetRtoMinutes?: number | null;
  lastSuccessfulSnapshotAt?: string | null;
  lastVerifiedFullRestoreAt?: string | null;
  snapshotAt?: string | null;
  effectiveRpoMinutes?: number | null;
  effectiveRtoMinutes?: number | null;
  rpoStatus: string;
  rtoStatus: string;
  componentRtoMinutes?: Record<string, number | null> | null;
  evidenceScope: BackupCoverageEvidenceScope;
  offsiteStatus: OffsiteStatus;
  lastOffsiteVerifiedAt: string | null;
}

export interface BackupJob {
  id: string;
  profileId: string;
  backupSetId?: string | null;
  snapshotAt: string | null;
  evidenceScope: BackupEvidenceScope;
  targetRef: string;
  profileVersion: number;
  component: string;
  scope: string;
  tenantId?: string | null;
  status: string;
  startedAt: string;
  completedAt?: string | null;
  snapshotRef?: string;
  manifestRef?: string;
  sha256: string;
  retentionUntil?: string | null;
  error?: string | null;
}

export interface BackupJobQuery {
  profile_id: string;
  limit?: number;
  cursor?: string;
}

export interface BackupJobPage extends PagedResult<BackupJob> {
  truncated: boolean;
}

export type RestoreScope = 'Full' | 'Tenant';
export type RestoreVerificationMode = 'isolated-manifest';
export type RestoreMeasurementStatus = 'not_measured' | 'measured';

export interface RestoreJob {
  id: string;
  profileId: string;
  backupIds: string[];
  profileVersion: number | null;
  profileComponents: string[];
  backupComponents: string[];
  scope: RestoreScope;
  tenantId: string | null;
  approvalRef: string;
  requester: string;
  approver: string | null;
  approvedAt: string | null;
  resolution: string | null;
  evidenceRef: string | null;
  evidenceSha256: string | null;
  verificationMode: RestoreVerificationMode | null;
  measurementStatus: RestoreMeasurementStatus;
  approvalAttemptId: string | null;
  approvalRequestHash: string;
  reportSha256: string | null;
  status: string;
  requestedAt: string;
  verifiedAt: string | null;
  rpoActualMinutes: number | null;
  rtoActualMinutes: number | null;
  reportRef: string;
  error: string | null;
}

export interface RestoreJobQuery {
  profile_id: string;
  limit?: number;
  cursor?: string;
}

export interface RestoreJobPage extends PagedResult<RestoreJob> {
  truncated: boolean;
}

export interface RestoreApprovalRequest {
  resolution: string;
  evidenceRef: string;
  verificationMode: RestoreVerificationMode;
}

export interface OpsAuditSummary {
  id: string;
  operator_id?: string | null;
  action?: string | null;
  target?: string | null;
  tenant_id?: string | null;
  created_at: string;
  request_id?: string | null;
  before_status?: string | null;
  after_status?: string | null;
  reason_recorded: boolean;
}

export type OpsAuditEvidenceKind =
  | 'tenant'
  | 'grant'
  | 'backup'
  | 'incident'
  | 'observability'
  | 'mutation'
  | 'unknown';

export interface OpsAuditEvidence {
  kind: OpsAuditEvidenceKind;
  tenant_id?: string | null;
  grant_id?: string | null;
  scope?: string | null;
  approval_ref?: string | null;
  decision?: string | null;
  profile_id?: string | null;
  profile_version?: number | null;
  backup_set_id?: string | null;
  restore_id?: string | null;
  components?: string[] | null;
  backup_ids?: string[] | null;
  evidence_sha256?: string | null;
  verification_mode?: string | null;
  backup_target_sha256?: string | null;
  report_ref?: string | null;
  incident_id?: string | null;
  severity?: string | null;
  evidence_refs?: string[] | null;
  postmortem_ref?: string | null;
  alert_id?: string | null;
  slo_name?: string | null;
  fingerprint?: string | null;
  service_name?: string | null;
  level?: string | null;
  evidence_ref?: string | null;
  applicable_silence_id?: string | null;
  sub_action?: string | null;
  mutation_id?: string | null;
  outcome?: string | null;
  state_kind?: string | null;
  source_audit_id?: string | null;
  source_action?: string | null;
}

export interface OpsAuditDetail extends OpsAuditSummary {
  schema_version: number;
  reason_sha256?: string | null;
  evidence: OpsAuditEvidence;
}

export type OpsAuditSort = 'createdAt' | 'operatorId' | 'action' | 'target' | 'id';

export interface OpsAuditQuery {
  operator?: string;
  action?: string;
  target?: string;
  requestId?: string;
  tenantId?: string;
  from?: string;
  to?: string;
  sort?: OpsAuditSort | string;
  direction?: 'asc' | 'desc' | string;
  limit?: number;
  cursor?: string;
}

export interface OpsAuditPage extends PagedResult<OpsAuditSummary> {
  truncated: boolean;
}

export interface PlatformComponentStatus {
  name: string;
  status: string;
  latencyMs: number | null;
  checkedAt: string | null;
  message: string;
}

export interface IncidentTimelineEntry {
  at: string;
  actor: string;
  action: string;
  message: string;
  request_id?: string | null;
  evidence_refs: string[];
}

export interface PublicPlatformIncident {
  id: string;
  title: string;
  severity: string;
  status: string;
  message: string;
  startedAt: string;
  resolvedAt: string | null;
}

export interface PlatformIncident {
  id: string;
  title: string;
  severity: string;
  status: string;
  message: string;
  public_impact: string | null;
  commander: string;
  owner: string;
  startedAt: string;
  acknowledged_at: string | null;
  acknowledged_by: string | null;
  resolvedAt: string | null;
  resolution: string | null;
  evidence_refs: string[];
  postmortem_ref: string | null;
  revision: number;
  timeline: IncidentTimelineEntry[];
}

export interface PlatformStatusFreshness {
  overall_status: string;
  snapshot_at: string | null;
  last_refreshed_at: string | null;
  generated_at: string;
  checked_at: string | null;
  components: PlatformComponentStatus[];
}

export interface PublicPlatformStatusDto extends PlatformStatusFreshness {
  incidents: PublicPlatformIncident[];
}

export interface DeploymentProfileDto {
  deployment_id: string | null;
  environment: string;
  build_version: string | null;
  operations_storage: 'json_files';
  read_at: string;
}

export interface PlatformStatusDto extends PlatformStatusFreshness {
  incidents: PlatformIncident[];
  deployment_profile: DeploymentProfileDto;
}

export interface IncidentPage extends PagedResult<PlatformIncident> {
  truncated: boolean;
}

export interface CreatePlatformIncidentRequest {
  title: string;
  message: string;
  public_impact: string;
  severity: string;
  commander: string;
  owner: string;
}

export interface IncidentResolutionRequest {
  resolution: string;
  evidence_ref: string;
  postmortem_ref?: string | null;
}

export interface ObservabilityProfile {
  mode: string;
  serviceName: string;
  elasticEnabled: boolean;
  metricIntervalSeconds: number;
}

export interface ElasticsearchIndex {
  name: string;
  documents?: number | null;
  storeSize?: string | null;
}

export interface ElasticsearchStatus {
  configured: boolean;
  reachable: boolean;
  clusterName?: string | null;
  status?: string | null;
  version?: string | null;
  nodes?: number | null;
  activePrimaryShards?: number | null;
  indices: ElasticsearchIndex[];
  checkedAt: string;
  error?: string | null;
}

export interface SloUpsertRequest {
  name: string;
  metric: string;
  target: number;
  windowDays: number;
  minimumSampleCount: number;
  dimension: 'Global' | 'TenantService';
  tenantId?: string | null;
  serviceName?: string | null;
  expectedVersion?: number | null;
}

export interface SloDefinition extends Omit<SloUpsertRequest, 'expectedVersion'> {
  version: number;
  deleted: boolean;
  deletedAt: string | null;
}

export interface SloDefinitionPage extends PagedResult<SloDefinition> {
  truncated: boolean;
}

export interface SloEvaluation {
  name: string;
  actual: number | null;
  target: number;
  passed: boolean | null;
  errorBudgetRemaining: number | null;
  level: string;
  alertId: string | null;
  evaluated_at: string | null;
  id: string;
  fingerprint: string;
  dimension: string;
  tenantId: string;
  serviceName: string;
  status: string;
  sampleCount: number;
  minimumSampleCount: number;
  windowSatisfied: boolean;
  alertStatus: string | null;
  alertSynchronized: boolean;
}

export interface SloEvaluationSnapshot extends PagedResult<SloEvaluation> {
  truncated: boolean;
}

export interface AlertHistoryEntry {
  at: string;
  actor: string;
  action: string;
  status: string;
  message?: string | null;
  request_id?: string | null;
  sub_action?: string | null;
  silence_id?: string | null;
}

export interface AlertRecord {
  id: string;
  tenantId: string;
  serviceName: string;
  sloName: string;
  fingerprint: string;
  level: string;
  status: string;
  message: string;
  runbook: string;
  traceId: string | null;
  owner: string;
  createdAt: string;
  updatedAt: string;
  acknowledgedAt: string | null;
  resolvedAt: string | null;
  acknowledgedBy: string | null;
  resolution: string | null;
  resolvedBy: string | null;
  sloVersion: number;
  recoveryObserved: boolean;
  revision: number;
  history: AlertHistoryEntry[];
}

export interface AlertPage extends PagedResult<AlertRecord> {
  truncated: boolean;
}

export interface AlertSilenceRecord {
  id: string;
  fingerprint: string;
  reason: string;
  approvedBy: string;
  expiresAt: string;
  createdAt: string;
  revokedAt: string | null;
  revokedBy: string | null;
  revision: number;
}

export interface AlertSilencePage extends PagedResult<AlertSilenceRecord> {
  truncated: boolean;
}

function writeRequest<T>(
  path: string,
  method: 'POST' | 'PUT' | 'PATCH' | 'DELETE',
  body: unknown,
  options?: WriteOptions,
  additionalHeaders?: HeadersInit
): Promise<T> {
  const headers: [string, string][] = [];
  if (additionalHeaders instanceof Headers) {
    additionalHeaders.forEach((value, key) => headers.push([key, value]));
  } else if (Array.isArray(additionalHeaders)) {
    headers.push(...additionalHeaders);
  } else if (additionalHeaders) {
    headers.push(...Object.entries(additionalHeaders));
  }
  if (options?.idempotencyKey !== undefined) headers.push(['Idempotency-Key', options.idempotencyKey]);
  if (options?.ifMatch !== undefined) headers.push(['If-Match', options.ifMatch]);
  return request<T>(path, {
    method,
    headers,
    signal: options?.signal,
    ...(body === undefined ? {} : { body: JSON.stringify(body) })
  });
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const requestSignal = createRequestSignal([init?.signal, getActiveRequestSignal()]);
  try {
    const method = (init?.method ?? 'GET').toUpperCase();
    const headers = new Headers(init?.headers);
    if (!headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
    if (!headers.has('X-Request-Id')) {
      try { headers.set('X-Request-Id', createUuidV4()); } catch { /* The server can correlate requests without this optional header. */ }
    }
    const pureValidation = path === '/ops/backup-profile/validate';
    if (path.startsWith('/ops') && !pureValidation && !['GET', 'HEAD', 'OPTIONS'].includes(method)) {
      if (!headers.has('Idempotency-Key')) headers.set('Idempotency-Key', createUuidV4());
      if (['PUT', 'PATCH', 'DELETE'].includes(method) && !headers.has('If-Match')) {
        let version: unknown;
        try { version = typeof init?.body === 'string' ? JSON.parse(init.body).version : undefined; } catch { /* server validates JSON */ }
        headers.set('If-Match', typeof version === 'number' ? `"${version}"` : '*');
      }
    }
    const response = await fetch(path, {
      ...init,
      credentials: path === '/public-status' ? 'omit' : 'include',
      signal: requestSignal.signal,
      headers
    });
    if (typeof window !== 'undefined' && response.status === 401) {
      window.dispatchEvent(new Event(OPS_UNAUTHORIZED_EVENT));
    }
    trackBrowserApiOutcome(response.status, response.headers.get('X-Request-Id') ?? undefined);
    if (!response.ok) {
      const body = await response.json().catch(() => null) as {
        error?: { code?: unknown };
        request_id?: unknown;
      } | null;
      const code = typeof body?.error?.code === 'string' ? body.error.code : 'UNKNOWN';
      const requestId = nonBlankString(response.headers.get('X-Request-Id')) ?? nonBlankString(body?.request_id);
      throw new ApiError(response.status, code, requestId);
    }
    return response.status === 204 ? undefined as T : await response.json() as T;
  } catch (error) {
    if (requestSignal.timedOut()) throw new ApiError(0, 'TIMEOUT');
    throw error;
  } finally {
    requestSignal.dispose();
  }
}

function listQueryString(query?: OpsListQuery): string {
  if (!query) return '';
  const params = new URLSearchParams();
  if (query.search?.trim()) params.set('search', query.search.trim());
  if (query.status) params.set('status', query.status);
  if (query.sort) params.set('sort', query.sort);
  if (query.direction) params.set('direction', query.direction);
  if (query.limit !== undefined) params.set('limit', String(query.limit));
  if (query.cursor) params.set('cursor', query.cursor);
  const value = params.toString();
  return value ? `?${value}` : '';
}

function auditQueryString(query: OpsAuditQuery): string {
  const normalized = normalizeOpsAuditQuery(query);
  const params = new URLSearchParams();
  if (normalized.operator) params.set('operator', normalized.operator);
  if (normalized.action) params.set('action', normalized.action);
  if (normalized.target) params.set('target', normalized.target);
  if (normalized.requestId) params.set('requestId', normalized.requestId);
  if (normalized.tenantId) params.set('tenantId', normalized.tenantId);
  if (normalized.from) params.set('from', normalized.from);
  if (normalized.to) params.set('to', normalized.to);
  if (query.sort?.trim()) params.set('sort', normalized.sort);
  if (query.direction?.trim()) params.set('direction', normalized.direction);
  if (query.limit !== undefined) params.set('limit', String(normalized.limit));
  if (normalized.cursor) params.set('cursor', normalized.cursor);
  const value = params.toString();
  return value ? `?${value}` : '';
}

const apiMethods = {
  me: () => request<OperatorSession>('/ops/auth/me'),
  login: () => request<{ display_name: string }>('/auth/dev-login', { method: 'POST' }),
  logout: () => request<void>('/auth/logout', { method: 'POST' }),
  tenants: (query?: OpsListQuery) => request<TenantPage>(`/ops/tenants${listQueryString(query)}`),
  tenantDetail: (tenantId: string) => request<TenantDetail>(`/ops/tenants/${encodeURIComponent(tenantId)}`),
  grants: (query?: OpsListQuery) => request<GrantPage>(`/ops/support-grants${listQueryString(query)}`),
  createGrant: (tenantId: string, approvalRef: string, options?: WriteOptions) => writeRequest<SupportGrant>(
    '/ops/support-grants', 'POST', { tenantId, scope: 'read-only', minutes: 30, approvalRef }, options),
  approveGrant: (id: string, options?: WriteOptions) => writeRequest<SupportGrant>(`/ops/support-grants/${id}/approve`, 'POST', undefined, options),
  revokeGrant: (id: string, options?: WriteOptions) => writeRequest<void>(`/ops/support-grants/${id}/revoke`, 'POST', undefined, options),
  setTenantStatus: (id: string, status: string, reason: string, version: number, options?: WriteOptions) =>
    writeRequest<TenantAccount>(`/ops/tenants/${encodeURIComponent(id)}/status`, 'PUT', { status, reason, version }, options),
  status: () => request<PublicPlatformStatusDto>('/public-status'),
  operationalStatus: () => request<PlatformStatusDto>('/ops/status'),
  refreshStatus: (options?: WriteOptions) => writeRequest<PlatformStatusDto>('/ops/status/refresh', 'POST', undefined, options),
  incidents: (query?: OpsListQuery) => request<IncidentPage>(`/ops/incidents${listQueryString(query)}`),
  incident: (id: string) => request<PlatformIncident>(`/ops/incidents/${encodeURIComponent(id)}`),
  createIncident: (incident: CreatePlatformIncidentRequest, options?: WriteOptions) => writeRequest<PlatformIncident>(
    '/ops/incidents', 'POST', incident, options),
  acknowledgeIncident: (id: string, options?: WriteOptions) => writeRequest<PlatformIncident>(
    `/ops/incidents/${encodeURIComponent(id)}/acknowledge`, 'POST', undefined, options),
  resolveIncident: (id: string, resolution: IncidentResolutionRequest, options?: WriteOptions) => writeRequest<PlatformIncident>(
    `/ops/incidents/${encodeURIComponent(id)}/resolve`, 'POST', resolution, options),
  observability: () => request<ObservabilityProfile>('/ops/observability/profile'),
  elasticsearch: () => request<ElasticsearchStatus>('/ops/observability/elasticsearch'),
  listSlos: (query?: OpsListQuery) => request<SloDefinitionPage>(`/ops/observability/slos${listQueryString(query)}`),
  getSlo: (name: string) => request<SloDefinition>(`/ops/observability/slos/${encodeURIComponent(name)}`),
  saveSlo: (slo: SloUpsertRequest, options?: WriteOptions) => writeRequest<SloDefinition>(
    '/ops/observability/slos', 'POST', slo,
    slo.expectedVersion == null ? options : { ...options, ifMatch: `"${slo.expectedVersion}"` }),
  deleteSlo: (name: string, version: number, options?: WriteOptions) => writeRequest<void>(
    `/ops/observability/slos/${encodeURIComponent(name)}`, 'DELETE', undefined, { ...options, ifMatch: `"${version}"` }),
  evaluateSlos: (query?: OpsListQuery) => request<SloEvaluationSnapshot>(`/ops/observability/evaluation${listQueryString(query)}`),
  evaluateSloSnapshot: (query?: OpsListQuery, options?: WriteOptions) => writeRequest<SloEvaluationSnapshot>(
    `/ops/observability/evaluate${listQueryString(query)}`, 'POST', undefined, options),
  alerts: (query?: OpsListQuery) => request<AlertPage>(`/ops/observability/alerts${listQueryString(query)}`),
  alert: (id: string) => request<AlertRecord>(`/ops/observability/alerts/${encodeURIComponent(id)}`),
  acknowledgeAlert: (id: string, options?: WriteOptions) => writeRequest<void>(`/ops/observability/alerts/${encodeURIComponent(id)}/acknowledge`, 'POST', undefined, options),
  resolveAlert: (id: string, resolution: string, options?: WriteOptions) => writeRequest<void>(
    `/ops/observability/alerts/${encodeURIComponent(id)}/resolve`, 'POST', { resolution }, options),
  silenceAlert: (fingerprint: string, reason: string, minutes: number, options?: WriteOptions) => writeRequest<AlertSilenceRecord>(
    '/ops/observability/alerts/silence', 'POST', { fingerprint, reason, minutes }, options),
  silences: (query?: OpsListQuery) => request<AlertSilencePage>(`/ops/observability/silences${listQueryString(query)}`),
  revokeSilence: (id: string, options?: WriteOptions) => writeRequest<AlertSilenceRecord>(
    `/ops/observability/silences/${encodeURIComponent(id)}/revoke`, 'POST', undefined, options),
  backups: () => request<BackupProfile[]>('/ops/backups'),
  validateBackupProfile: (profile: BackupProfile) => writeRequest<BackupProfileValidationResult>(
    '/ops/backup-profile/validate', 'POST', profile),
  saveBackupProfile: (profile: BackupProfile, expectedVersion: number, reason: string, options?: WriteOptions) =>
    writeRequest<BackupProfile>('/ops/backup-profile', 'PUT', { profile, expectedVersion, reason }, { ...options, ifMatch: `"${expectedVersion}"` }),
  backupCoverage: (profileId = 'default') => request<BackupCoverage>(`/ops/backup-coverage/${encodeURIComponent(profileId)}`),
  runBackup: (profileId = 'default', options?: WriteOptions) => writeRequest<BackupJob[]>('/ops/backups/run', 'POST', { profileId }, options),
  backupJobs: (query: BackupJobQuery) => request<BackupJobPage>(`/ops/backup-jobs?${new URLSearchParams({
    profile_id: query.profile_id,
    ...(query.limit !== undefined ? { limit: String(query.limit) } : {}),
    ...(query.cursor ? { cursor: query.cursor } : {})
  }).toString()}`),
  requestRestore: (backupIds: string[], scope: RestoreScope = 'Full', tenantId?: string, options?: WriteOptions) => writeRequest<RestoreJob>(
    '/ops/restores', 'POST', { backupIds, scope, ...(scope === 'Tenant' && tenantId ? { tenantId } : {}) }, options),
  approveRestore: (id: string, resolution: string, evidenceRef: string, verificationMode: RestoreVerificationMode, options?: WriteOptions) =>
    writeRequest<RestoreJob>(`/ops/restores/${encodeURIComponent(id)}/approve`, 'POST', { resolution, evidenceRef, verificationMode }, options),
  restoreJobs: (query: RestoreJobQuery) => request<RestoreJobPage>(`/ops/restores?${new URLSearchParams({
    profile_id: query.profile_id,
    ...(query.limit !== undefined ? { limit: String(query.limit) } : {}),
    ...(query.cursor ? { cursor: query.cursor } : {})
  }).toString()}`),
  audit: (query: OpsAuditQuery, options?: RequestOptions) =>
    request<OpsAuditPage>(`/ops/audit${auditQueryString(query)}`, { signal: options?.signal }),
  auditDetail: (id: string, options?: RequestOptions) =>
    request<OpsAuditDetail>(`/ops/audit/${encodeURIComponent(id)}`, { signal: options?.signal })
};

export const api = createRequestScopedApi(apiMethods);
