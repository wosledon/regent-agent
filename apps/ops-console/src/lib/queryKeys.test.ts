import { describe, expect, it } from 'vitest';
import { createOpsQueryClient } from './queryClient';
import { opsQueryKeys } from './queryKeys';

describe('Ops query scope', () => {
  it('includes the authenticated operator in every private query key', () => {
    expect(opsQueryKeys.tenants('operator-a')).not.toEqual(opsQueryKeys.tenants('operator-b'));
    expect(opsQueryKeys.grants('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.backupCoverage('operator-a', 'default')[1]).toBe('operator-a');
    expect(opsQueryKeys.restoreBackupEvidence('operator-a', 'default', ['job-2', 'job-1'])[1]).toBe('operator-a');
    expect(opsQueryKeys.audit('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.operationalStatus('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.incidents('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.incidentDetail('operator-a', 'incident-1')[1]).toBe('operator-a');
    expect(opsQueryKeys.alerts('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.sloDefinitionsPage('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.sloEvaluationsPage('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.alertsPage('operator-a')[1]).toBe('operator-a');
    expect(opsQueryKeys.alertDetail('operator-a', 'alert-1')[1]).toBe('operator-a');
    expect(opsQueryKeys.silencesPage('operator-a')[1]).toBe('operator-a');
  });

  it('normalizes audit filters and cursors while keeping list and detail keys operator-scoped', () => {
    const query = {
      operator: ' SRE ',
      action: ' Tenant.Status_Changed ',
      requestId: ' Request-1 ',
      tenantId: ' Tenant-A ',
      sort: 'CREATEDAT',
      direction: 'DESC',
      cursor: ' audit-cursor '
    };
    const normalizedQuery = {
      operator: 'sre',
      action: 'tenant.status_changed',
      requestId: 'Request-1',
      tenantId: 'Tenant-A',
      sort: 'createdAt',
      direction: 'desc',
      cursor: 'audit-cursor'
    };

    expect(opsQueryKeys.audit('operator-a', query)).toEqual(opsQueryKeys.audit('operator-a', normalizedQuery));
    expect(opsQueryKeys.audit('operator-a', query)).not.toEqual(opsQueryKeys.audit('operator-b', query));
    expect(opsQueryKeys.audit('operator-a', query)).not.toEqual(opsQueryKeys.audit('operator-a', { ...query, cursor: 'other' }));
    expect(opsQueryKeys.audit('operator-a', query)).not.toEqual(opsQueryKeys.audit('operator-a', { ...query, action: 'other' }));
    expect(opsQueryKeys.auditDetail('operator-a', 'audit-1')).toEqual(['ops', 'operator-a', 'audit-detail', 'audit-1']);
    expect(opsQueryKeys.auditDetail('operator-a', 'audit-1')).not.toEqual(opsQueryKeys.auditDetail('operator-b', 'audit-1'));
  });

  it('keeps the public status key independent of operator identity', () => {
    expect(opsQueryKeys.publicStatus()).toEqual(['public-status']);
  });

  it('isolates authenticated overview status from public status and other operators', () => {
    expect(opsQueryKeys.operationalStatus('operator-a')).toEqual(['ops', 'operator-a', 'status']);
    expect(opsQueryKeys.operationalStatus('operator-a')).not.toEqual(opsQueryKeys.publicStatus());
    expect(opsQueryKeys.operationalStatus('operator-a')).not.toEqual(opsQueryKeys.operationalStatus('operator-b'));
  });

  it('uses bounded foreground refresh defaults without mutation retries', () => {
    const client = createOpsQueryClient();
    const defaults = client.getDefaultOptions();
    expect(defaults.queries?.staleTime).toBe(15_000);
    expect(defaults.queries?.refetchOnWindowFocus).toBe(true);
    expect(defaults.queries?.refetchIntervalInBackground).toBe(false);
    expect(defaults.mutations?.retry).toBe(false);
  });
});
