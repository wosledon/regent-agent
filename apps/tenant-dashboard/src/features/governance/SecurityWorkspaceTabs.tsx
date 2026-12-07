import { useTranslation } from 'react-i18next';
import { canAccessTenantSection, getTenantAccess } from '../../app/accessPolicy';
import { useAuth } from '../../app/useAuth';
import { WorkspaceTabs } from '../common/WorkspaceTabs';

export type SecurityWorkspaceTab = 'security' | 'incidents';

export function SecurityWorkspaceTabs({ value }: { value: SecurityWorkspaceTab }) {
  const { t } = useTranslation();
  const { session } = useAuth();
  const access = getTenantAccess(session);
  const items = [
    ...(canAccessTenantSection(access, 'security') ? [{ value: 'security', label: t('security'), path: '/governance/security' }] : []),
    ...(canAccessTenantSection(access, 'incidents') ? [{ value: 'incidents', label: t('governancePage.securityIncidents'), path: '/governance/incidents' }] : [])
  ];
  return <WorkspaceTabs value={value} items={items} ariaLabel={t('governancePage.securityTabs')} />;
}
