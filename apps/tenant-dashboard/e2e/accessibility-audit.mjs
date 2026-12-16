/* global process, document, localStorage, console */
import { AxeBuilder } from '@axe-core/playwright';
import { chromium } from '@playwright/test';
import { mkdir, writeFile } from 'node:fs/promises';
import { randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const tenantBase = process.env.TENANT_URL ?? 'http://localhost:5173';
const opsBase = process.env.OPS_URL ?? 'http://localhost:4173';
const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const appDirectory = path.resolve(scriptDirectory, '..');
const repositoryRoot = path.resolve(appDirectory, '../..');
const reportPath = path.join(appDirectory, 'test-results/accessibility/report.json');

const tenantRoutes = [
  '/', '/butler', '/projects', '/organization', '/organization/manage',
  '/organization/collaboration', '/workflows', '/knowledge', '/performance',
  '/performance/actions', '/recruitment', '/agent-governance', '/evaluations',
  '/budget', '/budget/runtime', '/billing', '/models', '/journal', '/settings',
  '/governance/approvals', '/governance/action-center', '/governance/notifications',
  '/governance/incidents', '/governance/compliance', '/governance/security',
  '/governance/lifecycle', '/messages', '/dev/components'
];
const opsRoutes = ['/', '/tenants', '/support-grants', '/backups', '/audit', '/platform', '/observability'];

const tags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'];

function summarize(violations) {
  return violations.map(violation => ({
    id: violation.id,
    impact: violation.impact,
    help: violation.help,
    nodes: violation.nodes.map(node => ({
      target: node.target,
      html: node.html.slice(0, 300),
      failureSummary: node.failureSummary
    }))
  }));
}

async function auditPage(page, base, route, results, app) {
  await page.goto(base + route, { waitUntil: 'domcontentloaded' });
  await page.locator('#root').waitFor({ state: 'visible', timeout: 15000 });
  await page.waitForFunction(() => {
    const root = document.querySelector('#root');
    const text = (document.querySelector('main') ?? root)?.textContent?.trim() ?? '';
    return text.length > 0 && !document.querySelector('[role="progressbar"]:not([aria-valuenow])');
  }, null, { timeout: 20000 });
  await page.waitForTimeout(500);
  const analysis = await new AxeBuilder({ page }).withTags(tags).analyze();
  results.push({
    app,
    route,
    url: page.url(),
    violations: summarize(analysis.violations)
  });
}

async function login(context, base, email) {
  const response = await context.request.post(`${base}/auth/dev-login`, { data: { email } });
  if (!response.ok()) throw new Error(`Dev login failed for ${base}: HTTP ${response.status()}`);
}

let tenantId;
async function loginTenant(context) {
  const response = await context.request.post(`${tenantBase}/auth/dev-login`, { data: { email: 'owner@example.test' } });
  if (response.ok()) return;
  if (response.status() !== 404) throw new Error(`Dev login failed for ${tenantBase}: HTTP ${response.status()}`);
  const suffix = randomUUID();
  const registered = await context.request.post(`${tenantBase}/auth/register`, { data: {
    email: `a11y-${suffix}@example.test`, password: `Aa1!${suffix}${randomUUID()}`,
    displayName: 'Accessibility Audit', companyName: `Accessibility Audit ${suffix.slice(0, 8)}`
  } });
  if (!registered.ok()) throw new Error(`Tenant registration failed: HTTP ${registered.status()}`);
  tenantId = (await registered.json()).tenant_id;
  const started = await context.request.post(`${tenantBase}/v1/company/start`, { headers: { 'Idempotency-Key': randomUUID() } });
  if (!started.ok()) throw new Error(`Company start failed: HTTP ${started.status()} ${await started.text()}`);
}

await mkdir(path.dirname(reportPath), { recursive: true });
const report = {
  schemaVersion: 1,
  startedAt: new Date().toISOString(),
  tenantUrl: tenantBase,
  opsUrl: opsBase,
  tags,
  pages: [],
  success: false
};

let browser;
try {
  browser = await chromium.launch({ headless: true });

  const tenantContext = await browser.newContext({ locale: 'en-US', viewport: { width: 1440, height: 1000 } });
  await tenantContext.addInitScript(() => localStorage.setItem('regent.ui.locale', 'en-US'));
  await loginTenant(tenantContext);
  const tenantPage = await tenantContext.newPage();
  for (const route of tenantRoutes) await auditPage(tenantPage, tenantBase, route, report.pages, 'Tenant');

  const opsContext = await browser.newContext({ locale: 'en-US', viewport: { width: 1440, height: 1000 } });
  await opsContext.addInitScript(() => localStorage.setItem('regent.ui.locale', 'en-US'));
  await login(opsContext, opsBase);
  const opsPage = await opsContext.newPage();
  for (const route of opsRoutes) await auditPage(opsPage, opsBase, route, report.pages, 'Ops');

  const anonymous = await browser.newContext({ locale: 'en-US', viewport: { width: 1440, height: 1000 } });
  const anonymousPage = await anonymous.newPage();
  await auditPage(anonymousPage, tenantBase, '/login', report.pages, 'Anonymous');
  await auditPage(anonymousPage, opsBase, '/login', report.pages, 'Anonymous');
  await auditPage(anonymousPage, opsBase, '/status', report.pages, 'Anonymous');

  const violating = report.pages.filter(page => page.violations.length > 0);
  report.success = violating.length === 0;
  report.violatingPages = violating.length;
  report.totalViolations = report.pages.reduce((sum, page) => sum + page.violations.length, 0);
  report.completedAt = new Date().toISOString();
} catch (error) {
  report.error = error instanceof Error ? error.message : String(error);
} finally {
  await browser?.close();
  if (tenantId) {
    const purge = spawnSync('docker', ['compose', 'exec', '-T', 'controlplane', 'dotnet', 'RegentAgent.ControlPlane.dll', '--purge-tenants', 'PURGE', tenantId], { cwd: repositoryRoot, encoding: 'utf8' });
    report.cleanup = purge.status === 0 ? 'success' : `failed: ${purge.stderr}`;
    if (purge.status !== 0) report.success = false;
  }
  await writeFile(reportPath, JSON.stringify(report, null, 2));
  console.log(JSON.stringify({
    success: report.success,
    reportPath,
    pages: report.pages.length,
    violatingPages: report.violatingPages ?? 0,
    totalViolations: report.totalViolations ?? 0,
    error: report.error
  }));
}
process.exit(report.success ? 0 : 1);