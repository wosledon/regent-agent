import type { WorkspaceNavGroup } from '@regent/ui-shared';
import type { OperatorSession } from '../lib/api';
import {
  canReadOperationsAudit,
  canReadOperationsBackups,
  canReadOperationsObservability,
  canReadOperationsOverview,
  canReadOperationsPlatform,
  canReadOperationsSupport,
  canReadOperationsTenants
} from '../lib/operationsPermissions';

export interface OperationsNavigationOptions {
  translate: (key: string) => string;
  user: OperatorSession | null;
}

export function buildOperationsNavigation({ translate, user }: OperationsNavigationOptions): WorkspaceNavGroup[] {
  const t = translate;
  const groups: WorkspaceNavGroup[] = [
    {
      key: 'operate',
      label: t('shellLogin.groups.operate'),
      items: [
        ...(canReadOperationsOverview(user) ? [{ key: 'overview', label: t('shellLogin.links.overview'), path: '/', icon: 'overview' as const }] : []),
        ...(canReadOperationsTenants(user) ? [{ key: 'tenants', label: t('shellLogin.links.tenants'), path: '/tenants', icon: 'tenants' as const }] : []),
        ...(canReadOperationsSupport(user) ? [{ key: 'support', label: t('shellLogin.links.support'), path: '/support-grants', icon: 'support' as const }] : []),
        ...(canReadOperationsBackups(user) ? [{ key: 'backups', label: t('shellLogin.links.backups'), path: '/backups', icon: 'backups' as const }] : []),
        ...(canReadOperationsObservability(user) ? [{ key: 'observability', label: t('shellLogin.links.observability'), path: '/observability', icon: 'observability' as const }] : [])
      ]
    },
    {
      key: 'assure',
      label: t('shellLogin.groups.assure'),
      items: [
        ...(canReadOperationsAudit(user) ? [{ key: 'audit', label: t('shellLogin.links.audit'), path: '/audit', icon: 'audit' as const }] : []),
        ...(canReadOperationsPlatform(user) ? [{ key: 'platform', label: t('shellLogin.links.platform'), path: '/platform', icon: 'platform' as const }] : []),
        { key: 'status', label: t('shellLogin.links.status'), path: '/status', icon: 'status' }
      ]
    }
  ];
  return groups.filter(group => group.items.length > 0);
}
