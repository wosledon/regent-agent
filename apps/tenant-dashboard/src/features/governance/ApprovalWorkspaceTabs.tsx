import { useTranslation } from 'react-i18next';
import { canAccessTenantSection, getTenantAccess } from '../../app/accessPolicy';
import { useAuth } from '../../app/useAuth';
import { WorkspaceTabs } from '../common/WorkspaceTabs';

export type ApprovalWorkspaceTab = 'approvals' | 'actions' | 'notifications';

export function ApprovalWorkspaceTabs({ value }: { value: ApprovalWorkspaceTab }) {
  const { t } = useTranslation();
  const { session } = useAuth();
  const access = getTenantAccess(session);
  const items = [
    ...(canAccessTenantSection(access, 'governance') ? [{ value: 'approvals', label: t('governancePage.approvals'), path: '/governance/approvals' }] : []),
    ...(canAccessTenantSection(access, 'actionCenter') ? [{ value: 'actions', label: t('governancePage.actionCenter'), path: '/governance/action-center' }] : []),
    ...(canAccessTenantSection(access, 'notifications') ? [{ value: 'notifications', label: t('governancePage.notifications'), path: '/governance/notifications' }] : [])
  ];
  return <WorkspaceTabs value={value} items={items} ariaLabel={t('governancePage.approvalTabs')} />;
}
