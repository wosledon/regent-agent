import { createUuidV4 } from '../utils/uuid';

export interface BrowserTelemetrySample {
  metric: string;
  value: number;
  success: boolean;
  traceId?: string;
  detail?: string;
}

export interface BrowserTelemetryConfig {
  endpoint: string;
  serviceName: string;
  sampleRate?: number;
  release?: string;
}

const RequestTimeoutMs = 10_000;
const MaximumAttempts = 6;
const MaximumRetryAgeMs = 5 * 60_000;
const InitialRetryDelayMs = 250;
const MaximumRetryDelayMs = 30_000;
const MaximumQueueSamples = 50;
const ClsSessionGapMs = 1_000;
const ClsSessionDurationMs = 5_000;
const MaximumDiagnosticCounter = Number.MAX_SAFE_INTEGER;

export interface BrowserTelemetryDiagnostics {
  droppedSamples: number;
  overflowEvents: number;
}

let active: BrowserTelemetry | null = null;
let batchSequence = 0;
let droppedSamples = 0;
let overflowEvents = 0;

export function getBrowserTelemetryDiagnostics(): BrowserTelemetryDiagnostics {
  return { droppedSamples, overflowEvents };
}

function incrementCounter(value: number): number {
  return Math.min(MaximumDiagnosticCounter, value + 1);
}

function recordQueueOverflow(count: number): void {
  droppedSamples = Math.min(MaximumDiagnosticCounter, droppedSamples + count);
  overflowEvents = incrementCounter(overflowEvents);
}

function createBatchIdempotencyKey(): string {
  try {
    return createUuidV4();
  } catch {
    // Idempotency keys are not credentials; keep telemetry flowing when CSPRNG-backed UUIDs are unavailable.
    batchSequence += 1;
    return `browser-${Date.now().toString(36)}-${batchSequence.toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
  }
}

export function startBrowserTelemetry(config: BrowserTelemetryConfig): () => void {
  active?.dispose();
  droppedSamples = 0;
  overflowEvents = 0;
  if (!config.endpoint || (config.sampleRate ?? 1) <= 0) return () => undefined;
  const telemetry = new BrowserTelemetry(config);
  active = telemetry;
  telemetry.start();
  return () => telemetry.dispose();
}

export function trackBrowserPageView(path: string) {
  active?.pageView(path);
}

export function trackBrowserApiOutcome(status: number, requestId?: string) {
  active?.track('api.request', status, status >= 200 && status < 400, requestId);
}

export function sanitizeTelemetryPath(path: string): string {
  const withoutQuery = path.split(/[?#]/, 1)[0] || '/';
  return withoutQuery
    .replace(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/gi, ':id')
    .replace(/\d+/g, ':id')
    .replace(/\/{2,}/g, '/')
    .slice(0, 160);
}

export function vitalPassed(metric: string, value: number): boolean {
  if (metric === 'web.vital.lcp') return value <= 2500;
  if (metric === 'web.vital.cls') return value <= 0.1;
  if (metric === 'web.vital.inp') return value <= 200;
  return true;
}

interface PendingBrowserBatch {
  payload: string;
  idempotencyKey: string;
  attempts: number;
  createdAt: number;
}

class BrowserTelemetry {
  private readonly queue: BrowserTelemetrySample[] = [];
  private readonly cleanups: Array<() => void> = [];
  private flushTimer: ReturnType<typeof setTimeout> | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;
  private retryAt: number | null = null;
  private pendingBatch: PendingBrowserBatch | null = null;
  private activeController: AbortController | null = null;
  private sending = false;
  private disposed = false;
  private clsWindowStart: number | null = null;
  private clsLastShiftAt: number | null = null;
  private clsWindowValue = 0;
  private maximumCls = 0;
  private clsReported = false;

  constructor(private readonly config: BrowserTelemetryConfig) {}

  start() {
    this.listen(window, 'error', () => this.track('browser.error', 1, false));
    this.listen(window, 'unhandledrejection', () => this.track('browser.error', 1, false));
    this.observe('largest-contentful-paint', entry => this.track('web.vital.lcp', entry.startTime, vitalPassed('web.vital.lcp', entry.startTime)), true);
    this.observe('layout-shift', entry => this.recordLayoutShift(entry));
    this.observe('event', entry => this.track('web.vital.inp', entry.duration, vitalPassed('web.vital.inp', entry.duration)), true);
    this.listen(window, 'pagehide', () => {
      this.reportCls();
      this.flush();
    });
  }

  pageView(path: string) {
    this.track('web.page_view', performance.now(), true, undefined, sanitizeTelemetryPath(path));
  }

  private recordLayoutShift(entry: PerformanceEntry): void {
    const shift = entry as PerformanceEntry & { value: number; hadRecentInput?: boolean };
    if (this.disposed || shift.hadRecentInput || !Number.isFinite(shift.value) || shift.value <= 0) return;
    if (this.clsWindowStart === null || this.clsLastShiftAt === null
      || shift.startTime - this.clsLastShiftAt >= ClsSessionGapMs
      || shift.startTime - this.clsWindowStart >= ClsSessionDurationMs) {
      this.clsWindowStart = shift.startTime;
      this.clsWindowValue = 0;
    }
    this.clsLastShiftAt = shift.startTime;
    this.clsWindowValue += shift.value;
    this.maximumCls = Math.max(this.maximumCls, this.clsWindowValue);
  }

  private reportCls(): void {
    if (this.disposed || this.clsReported || this.maximumCls <= 0) return;
    this.clsReported = true;
    this.track('web.vital.cls', this.maximumCls, vitalPassed('web.vital.cls', this.maximumCls));
  }

  track(metric: string, value: number, success: boolean, traceId?: string, detail?: string) {
    if (this.disposed || Math.random() > (this.config.sampleRate ?? 1) || !Number.isFinite(value)) return;
    if (!/^[a-z0-9_.:-]{1,128}$/i.test(metric)) return;
    try {
      let generatedTraceId = traceId;
      if (!generatedTraceId) {
        try { generatedTraceId = createUuidV4(); } catch { /* Telemetry must not break page or error handlers. */ }
      }
      this.queue.push({ metric, value, success, ...(generatedTraceId ? { traceId: generatedTraceId } : {}), ...(detail ? { detail } : {}) });
      if (this.queue.length > MaximumQueueSamples) {
        const overflow = this.queue.length - MaximumQueueSamples;
        this.queue.splice(0, overflow);
        recordQueueOverflow(overflow);
      }
      this.scheduleInitialFlush();
    } catch { /* Telemetry is non-critical and must never escape an event handler. */ }
  }

  flush() {
    if (this.flushTimer) clearTimeout(this.flushTimer);
    this.flushTimer = null;
    if (this.disposed || this.sending || (!this.pendingBatch && this.queue.length === 0)) return;
    // pagehide may flush an initial batch, but it must never overtake an existing retry deadline.
    if (this.pendingBatch && this.retryTimer) return;
    if (this.pendingBatch && this.retryAt !== null && Date.now() < this.retryAt) return;
    try {
      if (!this.pendingBatch) {
        const payload = JSON.stringify({
          serviceName: this.config.serviceName,
          release: this.config.release,
          samples: this.queue.splice(0, MaximumQueueSamples)
        });
        this.pendingBatch = {
          payload,
          idempotencyKey: createBatchIdempotencyKey(),
          attempts: 0,
          createdAt: Date.now()
        };
      }
      this.retryAt = null;
      void this.sendPendingBatch();
    } catch {
      this.scheduleInitialFlush();
    }
  }

  private async sendPendingBatch() {
    const batch = this.pendingBatch;
    if (!batch || this.disposed) return;
    const controller = new AbortController();
    this.activeController = controller;
    this.sending = true;
    try {
      const response = await this.fetchWithTimeout(batch, controller);
      if (this.disposed || this.pendingBatch !== batch) return;
      if (response.ok || !this.shouldRetry(response.status)) {
        this.pendingBatch = null;
        return;
      }
      this.scheduleRetry(batch, response);
    } catch {
      if (this.disposed || this.pendingBatch !== batch) return;
      this.scheduleRetry(batch, null);
    } finally {
      if (this.activeController === controller) this.activeController = null;
      this.sending = false;
      if (!this.disposed && !this.pendingBatch && this.queue.length > 0 && !this.flushTimer)
        this.scheduleInitialFlush();
    }
  }

  private async fetchWithTimeout(batch: PendingBrowserBatch, controller: AbortController): Promise<Response> {
    let timeout: ReturnType<typeof setTimeout> | null = null;
    const deadline = new Promise<never>((_, reject) => {
      timeout = setTimeout(() => {
        controller.abort();
        reject(new Error('Telemetry request timed out.'));
      }, RequestTimeoutMs);
    });
    try {
      return await Promise.race([
        fetch(this.config.endpoint, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'Idempotency-Key': batch.idempotencyKey },
          body: batch.payload,
          keepalive: true,
          signal: controller.signal
        }),
        deadline
      ]);
    } finally {
      if (timeout) clearTimeout(timeout);
    }
  }

  private scheduleRetry(batch: PendingBrowserBatch, response: Response | null) {
    batch.attempts += 1;
    const elapsed = Date.now() - batch.createdAt;
    if (batch.attempts >= MaximumAttempts || elapsed >= MaximumRetryAgeMs) {
      this.pendingBatch = null;
      return;
    }
    const exponential = Math.min(MaximumRetryDelayMs, InitialRetryDelayMs * 2 ** (batch.attempts - 1));
    let delay = Math.floor(exponential * (0.5 + Math.random() * 0.5));
    const retryAfter = response ? this.retryAfterMilliseconds(response.headers.get('Retry-After')) : null;
    if (retryAfter !== null) delay = Math.min(MaximumRetryDelayMs, Math.max(delay, retryAfter));
    if (elapsed + delay > MaximumRetryAgeMs) {
      this.pendingBatch = null;
      return;
    }
    this.scheduleRetryTimer(delay);
  }

  private scheduleRetryTimer(delay: number) {
    if (this.disposed || this.retryTimer || !this.pendingBatch) return;
    this.retryAt = Date.now() + delay;
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      const remaining = this.retryAt === null ? 0 : this.retryAt - Date.now();
      if (remaining > 0) {
        this.scheduleRetryTimer(remaining);
        return;
      }
      this.retryAt = null;
      this.flush();
    }, delay);
  }

  private retryAfterMilliseconds(value: string | null): number | null {
    if (!value) return null;
    const seconds = Number(value);
    if (Number.isFinite(seconds)) return Math.max(0, seconds * 1000);
    const timestamp = Date.parse(value);
    return Number.isFinite(timestamp) ? Math.max(0, timestamp - Date.now()) : null;
  }

  private shouldRetry(status: number) {
    return status === 408 || status === 429 || status >= 500;
  }

  private scheduleInitialFlush() {
    if (this.disposed || this.pendingBatch || this.flushTimer || this.queue.length === 0) return;
    this.flushTimer = setTimeout(() => this.flush(), 2000);
  }

  dispose() {
    if (this.disposed) return;
    this.disposed = true;
    if (this.flushTimer) clearTimeout(this.flushTimer);
    this.flushTimer = null;
    if (this.retryTimer) clearTimeout(this.retryTimer);
    this.retryTimer = null;
    this.retryAt = null;
    this.activeController?.abort();
    this.activeController = null;
    this.pendingBatch = null;
    this.queue.length = 0;
    this.cleanups.splice(0).forEach(cleanup => cleanup());
    if (active === this) active = null;
  }

  private listen(target: Window, name: string, handler: EventListener) {
    target.addEventListener(name, handler);
    this.cleanups.push(() => target.removeEventListener(name, handler));
  }

  private observe(type: string, callback: (entry: PerformanceEntry) => void, buffered = false) {
    if (typeof PerformanceObserver === 'undefined') return;
    try {
      const observer = new PerformanceObserver(list => list.getEntries().forEach(callback));
      observer.observe({ type, buffered, ...(type === 'event' ? { durationThreshold: 40 } : {}) } as PerformanceObserverInit);
      this.cleanups.push(() => observer.disconnect());
    } catch { /* Unsupported web vital in this browser. */ }
  }
}
