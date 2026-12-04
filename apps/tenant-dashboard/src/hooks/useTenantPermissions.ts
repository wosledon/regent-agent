import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../app/useAuth';
import {
  canActivateRestrictedTools as canActivateRestrictedToolsAccess,
  canDecideApproval as canDecideApprovalAccess,
  canManageMemory as canManageMemoryAccess,
  canReadButlerReports as canReadButlerReportsAccess,
  canReadEmployees as canReadEmployeesAccess,
  canWriteTenant as canWriteTenantAccess,
  getTenantAccess,
  isOwnerRole as isOwnerRoleAccess,
  isPrimaryOwner as isPrimaryOwnerAccess,
  type TenantAccessSnapshot
} from '../app/accessPolicy';

export interface TenantPermissions {
  access: TenantAccessSnapshot;
  canWriteTenant: boolean;
  runWrite: <T>(action: () => T) => T;
  canDecideApproval: (actionType: string) => boolean;
  canManageMemory: boolean;
  canActivateRestrictedTools: boolean;
  canReadEmployees: boolean;
  canReadButlerReports: boolean;
  isPrimaryOwner: boolean;
  isOwnerRole: boolean;
}

export function useTenantPermissions(): TenantPermissions {
  const { session } = useAuth();
  const { t } = useTranslation();
  const access = useMemo(() => getTenantAccess(session), [session]);
  const canWriteTenant = canWriteTenantAccess(access);
  const writeRequiredMessage = t('access.readOnly.description');

  return useMemo(() => ({
    access,
    canWriteTenant,
    runWrite: <T>(action: () => T): T => {
      if (!canWriteTenant) throw new Error(writeRequiredMessage);
      return action();
    },
    canDecideApproval: (actionType: string) => canDecideApprovalAccess(access, actionType),
    canManageMemory: canManageMemoryAccess(access),
    canActivateRestrictedTools: canActivateRestrictedToolsAccess(access),
    canReadEmployees: canReadEmployeesAccess(access),
    canReadButlerReports: canReadButlerReportsAccess(access),
    isPrimaryOwner: isPrimaryOwnerAccess(access),
    isOwnerRole: isOwnerRoleAccess(access)
  }), [access, canWriteTenant, writeRequiredMessage]);
}
