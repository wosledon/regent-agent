import { afterEach, describe, expect, it, vi } from 'vitest';
import { getBrowserTelemetryDiagnostics, sanitizeTelemetryPath, startBrowserTelemetry, trackBrowserPageView, vitalPassed } from './browserTelemetry';

let stopTelemetry: (() => void) | undefined;

afterEach(() => {
  stopTelemetry?.();
  stopTelemetry = undefined;
  vi.clearAllTimers();
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('browser telemetry privacy and thresholds', () => {
  it('removes query strings and high-cardinality identifiers', () => {
    expect(sanitizeTelemetryPath('/projects/123e4567-e89b-12d3-a456-426614174000?token=secret#private'))
      .toBe('/projects/:id');
    expect(sanitizeTelemetryPath('/employees/42/timeline?employee=42')).toBe('/employees/:id/timeline');
  });

  it('uses Core Web Vital thresholds without sending page content', () => {
    expect(vitalPassed('web.vital.lcp', 2500)).toBe(true);
    expect(vitalPassed('web.vital.lcp', 2501)).toBe(false);
    expect(vitalPassed('web.vital.cls', 0.1)).toBe(true);
    expect(vitalPassed('web.vital.inp', 201)).toBe(false);
  });

  it('does not throw from page or error handlers when UUID generation is unavailable', () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', {});
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    expect(() => window.dispatchEvent(new Event('error'))).not.toThrow();
    expect(() => window.dispatchEvent(new Event('pagehide'))).not.toThrow();
    expect(fetchMock).toHaveBeenCalledOnce();
  });

  it('does not throw when the transport fails', () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    vi.stubGlobal('fetch', vi.fn(() => { throw new Error('fetch failed'); }));
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    expect(() => window.dispatchEvent(new Event('error'))).not.toThrow();
    expect(() => window.dispatchEvent(new Event('pagehide'))).not.toThrow();
  });

  it('sends each batch with keepalive fetch and an Idempotency-Key header', async () => {
    vi.useFakeTimers();
    let sequence = 0;
    vi.stubGlobal('crypto', {
      randomUUID: () => `123e4567-e89b-42d3-a456-${(++sequence).toString(16).padStart(12, '0')}`
    });
    const beacon = vi.fn();
    Object.defineProperty(navigator, 'sendBeacon', { configurable: true, value: beacon });
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test', release: 'test-release' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);

    expect(fetchMock).toHaveBeenCalledOnce();
    expect(beacon).not.toHaveBeenCalled();
    const [endpoint, init] = fetchMock.mock.calls[0];
    expect(endpoint).toBe('/telemetry/browser');
    expect(init).toMatchObject({ method: 'POST', keepalive: true });
    expect(init.headers).toMatchObject({
      'Content-Type': 'application/json',
      'Idempotency-Key': expect.stringMatching(/^[0-9a-f-]{36}$/)
    });
    const body = JSON.parse(init.body);
    expect(body.release).toBe('test-release');
    expect(body.samples).toHaveLength(2);
    expect(body).not.toHaveProperty('idempotencyKey');
  });

  it('sends the accepted release and sanitized detail fields', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test', release: '2026.11' });

    trackBrowserPageView('/projects/42?token=secret');
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);

    const body = JSON.parse(fetchMock.mock.calls[0][1].body);
    expect(body.release).toBe('2026.11');
    expect(body.samples[0].detail).toBe('/projects/:id');
  });

  it('reuses the same payload and key when a transport failure is retried', async () => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0);
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn()
      .mockRejectedValueOnce(new Error('response lost'))
      .mockResolvedValueOnce(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    await vi.advanceTimersByTimeAsync(124);
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1][1].body).toBe(fetchMock.mock.calls[0][1].body);
    expect(fetchMock.mock.calls[1][1].headers).toEqual(fetchMock.mock.calls[0][1].headers);
  });

  it('aborts a never-settling fetch at the overall request timeout', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn((_endpoint: string, init: RequestInit) => new Promise<Response>(() => {
      expect(init.signal).toBeInstanceOf(AbortSignal);
    }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    const firstSignal = fetchMock.mock.calls[0][1].signal as AbortSignal;
    await vi.advanceTimersByTimeAsync(10_250);

    expect(firstSignal.aborted).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('caps persistent transport rejection retries and releases the pending batch', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn().mockRejectedValue(new Error('offline'));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.runAllTimersAsync();

    expect(fetchMock).toHaveBeenCalledTimes(6);
    expect(fetchMock.mock.calls.every(([, init]) => init.body === fetchMock.mock.calls[0][1].body)).toBe(true);
    expect(fetchMock.mock.calls.every(([, init]) => init.headers['Idempotency-Key'] === fetchMock.mock.calls[0][1].headers['Idempotency-Key'])).toBe(true);
  });

  it.each([429, 503])('honors Retry-After for %i without changing payload or key', async status => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(null, { status, headers: { 'Retry-After': '1' } }))
      .mockResolvedValueOnce(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(999);
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1][1].body).toBe(fetchMock.mock.calls[0][1].body);
    expect(fetchMock.mock.calls[1][1].headers).toEqual(fetchMock.mock.calls[0][1].headers);
  });

  it('applies exponential backoff jitter within the documented range', async () => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0);
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn()
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValueOnce(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(124);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('honors Retry-After HTTP dates and caps long server delays', async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-01-01T00:00:00Z'));
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(null, {
        status: 429,
        headers: { 'Retry-After': 'Thu, 01 Jan 2026 00:00:02 GMT' }
      }))
      .mockResolvedValueOnce(new Response(null, { status: 503, headers: { 'Retry-After': '120' } }))
      .mockResolvedValueOnce(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(1999);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(29_999);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it('cancels a scheduled retry when disposed', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn()
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValueOnce(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    stopTelemetry();
    stopTelemetry = undefined;
    await vi.runAllTimersAsync();

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('aborts in-flight work and cancels retries on disposal', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn<(endpoint: string, init: RequestInit) => Promise<Response>>(
      () => new Promise<Response>(() => undefined)
    );
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    window.dispatchEvent(new Event('error'));
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    const signal = fetchMock.mock.calls[0][1].signal as AbortSignal;
    stopTelemetry();
    stopTelemetry = undefined;
    await vi.runAllTimersAsync();

    expect(signal.aborted).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('reports the maximum accumulated CLS session window', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    const observers: Array<{ type: string; emit: (entries: PerformanceEntry[]) => void }> = [];
    class TestPerformanceObserver {
      type = '';
      constructor(private readonly callback: (list: { getEntries: () => PerformanceEntry[] }) => void) {}
      observe(options: PerformanceObserverInit) {
        this.type = String(options.type);
        observers.push({ type: this.type, emit: entries => this.callback({ getEntries: () => entries }) });
      }
      disconnect() {}
    }
    vi.stubGlobal('PerformanceObserver', TestPerformanceObserver);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });
    const layoutObserver = observers.find(observer => observer.type === 'layout-shift');
    expect(layoutObserver).toBeDefined();

    layoutObserver!.emit([
      { startTime: 100, value: 0.04, hadRecentInput: false } as unknown as PerformanceEntry,
      { startTime: 600, value: 0.03, hadRecentInput: false } as unknown as PerformanceEntry
    ]);
    layoutObserver!.emit([
      { startTime: 1_600, value: 0.02, hadRecentInput: false } as unknown as PerformanceEntry
    ]);
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);

    const body = JSON.parse(fetchMock.mock.calls[0][1].body);
    expect(body.samples).toEqual([
      expect.objectContaining({ metric: 'web.vital.cls', value: 0.07, success: true })
    ]);
  });

  it('exposes queue overflow diagnostics while retaining the bounded newest samples', async () => {
    vi.useFakeTimers();
    vi.stubGlobal('crypto', { randomUUID: () => '123e4567-e89b-42d3-a456-426614174000' });
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal('fetch', fetchMock);
    stopTelemetry = startBrowserTelemetry({ endpoint: '/telemetry/browser', serviceName: 'test' });

    for (let index = 0; index < 55; index += 1) window.dispatchEvent(new Event('error'));

    expect(getBrowserTelemetryDiagnostics()).toEqual({ droppedSamples: 5, overflowEvents: 5 });
    window.dispatchEvent(new Event('pagehide'));
    await vi.advanceTimersByTimeAsync(0);
    const body = JSON.parse(fetchMock.mock.calls[0][1].body);
    expect(body.samples).toHaveLength(50);
  });
});
