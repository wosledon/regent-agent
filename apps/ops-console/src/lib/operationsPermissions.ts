import type { OperatorSession } from './api';
import { isOperatorSession, type OperationsCapability } from './operatorSession';

export function hasOperationsCapability(user: OperatorSession | null, capability: OperationsCapability): boolean {
  return isOperatorSession(user) && user.capabilities.includes(capability);
}

export function canReadOperationsAudit(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'audit.read');
}

export function canWriteOperations(user: OperatorSession | null): boolean {
  return isOperatorSession(user) && user.can_write;
}

export function canReadOperationsTenants(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'tenants.read');
}

export function canWriteOperationsTenants(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'tenants.write');
}

export function canReadOperationsSupport(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'support.read');
}

export function canWriteOperationsSupport(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'support.write');
}

export function canReadOperationsPlatform(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'platform.read');
}

export function canWriteOperationsPlatform(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'platform.write');
}

export function canReadOperationsObservability(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'observability.read');
}

export function canWriteOperationsObservability(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'observability.write');
}

export function canReadOperationsBackups(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'backups.read');
}

export function canWriteOperationsBackups(user: OperatorSession | null): boolean {
  return hasOperationsCapability(user, 'backups.write');
}

export function canReadOperationsOverview(user: OperatorSession | null): boolean {
  return canReadOperationsTenants(user)
    && canReadOperationsSupport(user)
    && canReadOperationsPlatform(user)
    && canReadOperationsObservability(user)
    && canReadOperationsBackups(user);
}
