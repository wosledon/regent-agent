import { describe, expect, it } from 'vitest';
import type { OpsAuditSummary } from './api';
import { auditCsvColumns, auditCsvFilename, buildAuditCsv, neutralizeAuditCsvFormula } from './auditCsv';

const row: OpsAuditSummary = {
  id: 'audit-1',
  created_at: '2026-11-25T10:00:00Z',
  operator_id: 'operator-42',
  action: 'Tenant.Suspended',
  target: 'tenant-alpha',
  tenant_id: 'tenant-alpha',
  request_id: 'request-1',
  before_status: 'Active',
  after_status: 'Suspended',
  reason_recorded: true
};

describe('audit CSV', () => {
  it('writes the exact current-page columns and RFC4180 rows', () => {
    const csv = buildAuditCsv([row]);
    expect(auditCsvColumns).toEqual([
      'id', 'created_at', 'operator_id', 'action', 'target', 'tenant_id',
      'request_id', 'before_status', 'after_status', 'reason_recorded'
    ]);
    expect(csv).toBe(
      'id,created_at,operator_id,action,target,tenant_id,request_id,before_status,after_status,reason_recorded\r\n' +
      'audit-1,2026-11-25T10:00:00Z,operator-42,Tenant.Suspended,tenant-alpha,tenant-alpha,request-1,Active,Suspended,true\r\n'
    );
  });

  it('quotes commas, quotes and newlines and neutralizes formula-leading values', () => {
    const csv = buildAuditCsv([{
      ...row,
      id: '=HYPERLINK("https://evil.example")',
      operator_id: '+SUM(1,2)',
      action: '@cmd',
      target: 'target,with,commas',
      request_id: 'line\nbreak',
      reason_recorded: false
    }]);
    expect(csv).toContain(`'=HYPERLINK(""https://evil.example"")`);
    expect(csv).toContain("'+SUM(1,2)");
    expect(csv).toContain("'@cmd");
    expect(csv).toContain('"target,with,commas"');
    expect(csv).toContain('"line\nbreak"');
    expect(csv).toContain(',false\r\n');
  });

  it('neutralizes only formula-leading text and preserves ordinary identifiers', () => {
    expect(neutralizeAuditCsvFormula('=1+1')).toBe("'=1+1");
    expect(neutralizeAuditCsvFormula('  -2+3')).toBe("'  -2+3");
    expect(neutralizeAuditCsvFormula('audit-1')).toBe('audit-1');
    expect(neutralizeAuditCsvFormula('request@example.test')).toBe('request@example.test');
  });

  it('creates a snapshot-specific current-page filename', () => {
    expect(auditCsvFilename('2026-11-25T10:01:00Z')).toBe('ops-audit-current-page-2026-11-25T10-01-00Z.csv');
  });
});
