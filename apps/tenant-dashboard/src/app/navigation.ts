import type { IconName, WorkspaceNavGroup, WorkspaceNavItem } from '@regent/ui-shared';
import { canAccessTenantSection, type TenantAccessSnapshot, type TenantSection } from './accessPolicy';

export interface TenantNavigationOptions {
  translate: (key: string) => string;
  access: TenantAccessSnapshot;
  canReadChat: boolean;
  canReadCollaboration: boolean;
  development: boolean;
}

export function buildTenantNavigation({ translate, access, canReadChat, canReadCollaboration, development }: TenantNavigationOptions): WorkspaceNavGroup[] {
  const t = translate;
  const item = (section: TenantSection, key: string, label: string, path: string, icon: IconName): WorkspaceNavItem[] =>
    canAccessTenantSection(access, section) ? [{ key, label, path, icon }] : [];
  const groups: WorkspaceNavGroup[] = [
    { key: 'overview', items: item('dashboard', 'dashboard', t('dashboard'), '/', 'overview') },
    {
      key: 'delivery',
      label: t('shell.groups.delivery'),
      items: [
        ...item('projects', 'projects', t('projects'), '/projects', 'projects'),
        ...item('butler', 'butler', t('butler'), '/butler', 'agent')
      ]
    },
    {
      key: 'organization',
      label: t('shell.groups.organization'),
      items: [
        ...item('organization', 'organization', t('organization'), '/organization', 'organization'),
        ...item('organizationManage', 'organizationManage', t('organizationManage'), '/organization/manage', 'people'),
        ...(canReadCollaboration && access.sessionDataValid && !access.restricted ? [{ key: 'collaboration', label: t('collaboration'), path: '/organization/collaboration', icon: 'activity' as const }] : []),
        ...item('workflows', 'workflows', t('workflows'), '/workflows', 'workflow'),
        ...item('recruitment', 'recruitment', t('recruitment'), '/recruitment', 'recruitment'),
        ...item('performance', 'performance', t('performance'), '/performance', 'performance'),
        ...item('performanceActions', 'performanceActions', t('performanceActions'), '/performance/actions', 'approval')
      ]
    },
    ...(canReadChat && access.sessionDataValid && !access.restricted ? [{
      key: 'communication',
      label: t('shell.groups.communication'),
      items: [{ key: 'messages', label: t('messages'), path: '/messages', icon: 'messages' as const }]
    }] : []),
    {
      key: 'intelligence',
      label: t('shell.groups.intelligence'),
      items: [
        ...item('models', 'models', t('models'), '/models', 'models'),
        ...item('budget', 'budget', t('budget'), '/budget', 'budget'),
        ...item('runtimePolicy', 'runtimePolicy', t('runtimePolicy'), '/budget/runtime', 'schedule'),
        ...item('billing', 'billing', t('billing'), '/billing', 'billing'),
        ...item('knowledge', 'knowledge', t('knowledge'), '/knowledge', 'knowledge'),
        ...item('journal', 'journal', t('journal'), '/journal', 'journal')
      ]
    },
    {
      key: 'governance',
      label: t('shell.groups.governance'),
      items: [
        ...item('agentGovernance', 'agentGovernance', t('agentGovernance'), '/agent-governance', 'agentGovernance'),
        ...item('evaluations', 'evaluations', t('evaluations'), '/evaluations', 'evaluations'),
        ...item('governance', 'governance', t('governance'), '/governance/approvals', 'governance'),
        ...item('actionCenter', 'actionCenter', t('actionCenter'), '/governance/action-center', 'approvals'),
        ...item('notifications', 'notifications', t('notifications'), '/governance/notifications', 'notifications'),
        ...item('security', 'security', t('security'), '/governance/security', 'security'),
        ...item('incidents', 'incidents', t('governancePage.securityIncidents'), '/governance/incidents', 'security'),
        ...item('lifecycle', 'lifecycle', t('lifecycle'), '/governance/lifecycle', 'lifecycle'),
        ...item('compliance', 'compliance', t('compliance'), '/governance/compliance', 'compliance')
      ]
    },
    {
      key: 'settings',
      label: t('shell.groups.settings'),
      items: [
        ...item('settings', 'settings', t('settings'), '/settings', 'settings'),
        ...(development && !access.restricted ? item('development', 'components', t('components'), '/dev/components', 'components') : [])
      ]
    }
  ];
  return groups.filter(group => group.items.length > 0);
}
