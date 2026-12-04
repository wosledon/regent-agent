import { lazy, Suspense, type ReactNode } from 'react';
import { Navigate, Outlet, Route, Routes, useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { LoadingState, buildLoginPath } from '@regent/ui-shared';
import { LocalizedErrorState } from './components/LocalizedStates';
import { AuthProvider } from './app/AuthProvider';
import { AppShell } from './app/AppShell';
import { useAuth } from './app/useAuth';
import {
  canReadOperationsAudit,
  canReadOperationsBackups,
  canReadOperationsObservability,
  canReadOperationsOverview,
  canReadOperationsPlatform,
  canReadOperationsSupport,
  canReadOperationsTenants,
  canWriteOperationsBackups,
  canWriteOperationsObservability,
  canWriteOperationsPlatform,
  canWriteOperationsSupport,
  canWriteOperationsTenants
} from './lib/operationsPermissions';
import { LoginPage } from './pages/LoginPage';
import { StatusPage } from './pages/StatusPage';

const AuditPage = lazy(() => import('./pages/AuditPage').then(module => ({ default: module.AuditPage })));
const BackupsPage = lazy(() => import('./pages/BackupsPage').then(module => ({ default: module.BackupsPage })));
const OverviewPage = lazy(() => import('./pages/OverviewPage').then(module => ({ default: module.OverviewPage })));
const ObservabilityPage = lazy(() => import('./pages/ObservabilityPage').then(module => ({ default: module.ObservabilityPage })));
const SupportPage = lazy(() => import('./pages/SupportPage').then(module => ({ default: module.SupportPage })));
const TenantDetailPage = lazy(() => import('./pages/TenantDetailPage').then(module => ({ default: module.TenantDetailPage })));
const TenantsPage = lazy(() => import('./pages/TenantsPage').then(module => ({ default: module.TenantsPage })));

function RouteFallback() {
  const { t } = useTranslation();
  return <LoadingState label={t('common.loading')} />;
}

export function App() {
  return <Suspense fallback={<RouteFallback />}>
    <Routes>
      <Route path="/status" element={<StatusPage />} />
      <Route path="*" element={<AuthProvider><OperationsRoutes /></AuthProvider>} />
    </Routes>
  </Suspense>;
}

function OperationsRoutes() {
  const { user } = useAuth();
  const canReadAudit = canReadOperationsAudit(user);
  const canReadSupport = canReadOperationsSupport(user);
  const operatorId = user?.operator_id ?? '';
  return <Routes>
    <Route path="/login" element={<LoginPage />} />
    <Route element={<Protected />}>
      <Route element={<AppShell />}>
        <Route index element={<CapabilityRoute allowed={canReadOperationsOverview(user)}><OverviewPage operatorId={operatorId} /></CapabilityRoute>} />
        <Route path="tenants" element={<CapabilityRoute allowed={canReadOperationsTenants(user)}><TenantsPage operatorId={operatorId} canWrite={canWriteOperationsTenants(user)} /></CapabilityRoute>} />
        <Route path="tenants/:tenantId" element={<CapabilityRoute allowed={canReadOperationsTenants(user)}><TenantDetailPage operatorId={operatorId} canReadAudit={canReadAudit} canReadSupport={canReadSupport} /></CapabilityRoute>} />
        <Route path="support-grants" element={<CapabilityRoute allowed={canReadOperationsSupport(user)}><SupportPage operatorId={operatorId} canWrite={canWriteOperationsSupport(user)} canReadTenants={canReadOperationsTenants(user)} /></CapabilityRoute>} />
        <Route path="support" element={<CapabilityRoute allowed={canReadOperationsSupport(user)}><SupportRedirect /></CapabilityRoute>} />
        <Route path="backups" element={<CapabilityRoute allowed={canReadOperationsBackups(user)}><BackupsPage operatorId={operatorId} canWrite={canWriteOperationsBackups(user)} /></CapabilityRoute>} />
        <Route path="audit" element={<AuditRoute operatorId={operatorId} />} />
        <Route path="platform" element={<CapabilityRoute allowed={canReadOperationsPlatform(user)}><StatusPage operational canWrite={canWriteOperationsPlatform(user)} operatorId={operatorId} /></CapabilityRoute>} />
        <Route path="observability" element={<CapabilityRoute allowed={canReadOperationsObservability(user)}><ObservabilityPage operatorId={operatorId} canWrite={canWriteOperationsObservability(user)} /></CapabilityRoute>} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Route>
  </Routes>;
}

function AuditRoute({ operatorId }: { operatorId: string }) {
  const { user } = useAuth();
  const { t } = useTranslation();
  return canReadOperationsAudit(user)
    ? <AuditPage operatorId={operatorId} />
    : <LocalizedErrorState message={t('common.errors.permissionDenied')} permissionDenied />;
}

function CapabilityRoute({ allowed, children }: { allowed: boolean; children: ReactNode }) {
  const { t } = useTranslation();
  return allowed
    ? children
    : <LocalizedErrorState message={t('common.errors.permissionDenied')} permissionDenied />;
}

function NotFound() {
  const { t } = useTranslation();
  return <LocalizedErrorState message={t('common.errors.notFound')} />;
}

function SupportRedirect() {
  const location = useLocation();
  return <Navigate to={`/support-grants${location.search}${location.hash}`} replace />;
}

function Protected() {
  const { status, retry } = useAuth();
  const { t } = useTranslation();
  const location = useLocation();
  if (status === 'checking') return <LoadingState label={t('auth.loading.checking')} />;
  if (status === 'permission-denied' || status === 'error') {
    const message = status === 'permission-denied' ? t('common.errors.permissionDenied') : t('common.errors.sessionVerification');
    return <LocalizedErrorState message={message} onRetry={() => void retry().catch(() => undefined)} />;
  }
  if (status === 'anonymous') {
    const target = `${location.pathname}${location.search}${location.hash}`;
    return <Navigate to={buildLoginPath(target)} replace />;
  }
  return <Outlet />;
}
