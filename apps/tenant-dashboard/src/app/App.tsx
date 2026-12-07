import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AuthProvider } from './AuthProvider';
import { useAuth } from './useAuth';
import { AppShell } from './AppShell';
import { ComponentGalleryPage, ContentContainer, ErrorState, LoadingState, PageHeader, buildLoginPath } from '@regent/ui-shared';
import { lazy, Suspense, type ReactNode } from 'react';
import { LocalizedPermissionDenied } from '../features/common/LocalizedPermissionDenied';
import { canAccessTenantSection, canReadChat, canReadCollaboration, getTenantAccess, type TenantSection } from './accessPolicy';
import { LoginPage } from '../pages/LoginPage';

const SettingsPage = lazy(() => import('../pages/SettingsPage').then(module => ({ default: module.SettingsPage })));
const DashboardPage = lazy(() => import('../features/dashboard/DashboardPage').then(module => ({ default: module.DashboardPage })));
const ButlerPage = lazy(() => import('../features/butler/ButlerPage').then(module => ({ default: module.ButlerPage })));
const ProjectListPage = lazy(() => import('../features/projects/ProjectListPage').then(module => ({ default: module.ProjectListPage })));
const ProjectDetailPage = lazy(() => import('../features/projects/ProjectDetailPage').then(module => ({ default: module.ProjectDetailPage })));
const DeliveryPage = lazy(() => import('../features/projects/DeliveryPage').then(module => ({ default: module.DeliveryPage })));
const EmployeeListPage = lazy(() => import('../features/organization/EmployeeListPage').then(module => ({ default: module.EmployeeListPage })));
const OrganizationPage = lazy(() => import('../features/organization/OrganizationPage').then(module => ({ default: module.OrganizationPage })));
const EmployeeDetailPage = lazy(() => import('../features/organization/EmployeeDetailPage').then(module => ({ default: module.EmployeeDetailPage })));
const CollaborationPage = lazy(() => import('../features/collaboration/CollaborationPage').then(module => ({ default: module.CollaborationPage })));
const ApprovalListPage = lazy(() => import('../features/governance/ApprovalListPage').then(module => ({ default: module.ApprovalListPage })));
const ApprovalPage = lazy(() => import('../features/governance/ApprovalPage').then(module => ({ default: module.ApprovalPage })));
const ActionCenterPage = lazy(() => import('../features/governance/ActionCenterPage').then(module => ({ default: module.ActionCenterPage })));
const CompliancePage = lazy(() => import('../features/governance/CompliancePage').then(module => ({ default: module.CompliancePage })));
const GovernancePage = lazy(() => import('../features/governance/GovernancePage').then(module => ({ default: module.GovernancePage })));
const LifecyclePage = lazy(() => import('../features/governance/LifecyclePage').then(module => ({ default: module.LifecyclePage })));
const IncidentsPage = lazy(() => import('../features/governance/IncidentsPage').then(module => ({ default: module.IncidentsPage })));
const NotificationsPage = lazy(() => import('../features/governance/NotificationsPage').then(module => ({ default: module.NotificationsPage })));
const MessagesPage = lazy(() => import('../features/chat/MessagesPage').then(module => ({ default: module.MessagesPage })));
const WorkflowsPage = lazy(() => import('../features/workflows/WorkflowsPage').then(module => ({ default: module.WorkflowsPage })));
const MemoryPage = lazy(() => import('../features/memory/MemoryPage').then(module => ({ default: module.MemoryPage })));
const PerformancePage = lazy(() => import('../features/performance/PerformancePage').then(module => ({ default: module.PerformancePage })));
const PerformanceActionsPage = lazy(() => import('../features/performance/PerformanceActionsPage').then(module => ({ default: module.PerformanceActionsPage })));
const RecruitmentPage = lazy(() => import('../features/performance/RecruitmentPage').then(module => ({ default: module.RecruitmentPage })));
const AgentGovernancePage = lazy(() => import('../features/agents/AgentGovernancePage').then(module => ({ default: module.AgentGovernancePage })));
const EvaluationPage = lazy(() => import('../features/evaluation/EvaluationPage').then(module => ({ default: module.EvaluationPage })));
const BudgetPage = lazy(() => import('../features/budget/BudgetPage').then(module => ({ default: module.BudgetPage })));
const BillingPage = lazy(() => import('../features/billing/BillingPage').then(module => ({ default: module.BillingPage })));
const RuntimePolicyPage = lazy(() => import('../features/budget/RuntimePolicyPage').then(module => ({ default: module.RuntimePolicyPage })));
const ModelsPage = lazy(() => import('../features/models/ModelsPage').then(module => ({ default: module.ModelsPage })));
const JournalPage = lazy(() => import('../features/journal/JournalPage').then(module => ({ default: module.JournalPage })));

function ReadAccessDenied() {
  return <LocalizedPermissionDenied compact />;
}

function SectionRoute({ section, children }: { section: TenantSection; children: ReactNode }) {
  const { session } = useAuth();
  return canAccessTenantSection(getTenantAccess(session), section) ? children : <ReadAccessDenied />;
}

function CollaborationRoute() {
  const { session } = useAuth();
  return canReadCollaboration(session) ? <CollaborationPage /> : <ReadAccessDenied />;
}

function MessagesRoute() {
  const { session } = useAuth();
  return canReadChat(session) ? <MessagesPage /> : <ReadAccessDenied />;
}

function ProtectedShell() {
  const { status, error, retry } = useAuth();
  const { t } = useTranslation();
  const location = useLocation();
  if (status === 'checking') return <LoadingState label={t('auth.loading.checking')} />;
  if (status === 'permission-denied') return <LocalizedPermissionDenied />;
  if (status === 'error') {
    return <ErrorState message={error ?? t('auth.errors.unexpected')} onRetry={() => void retry().catch(() => undefined)} />;
  }
  if (status === 'anonymous') {
    const target = `${location.pathname}${location.search}${location.hash}`;
    return <Navigate to={buildLoginPath(target)} replace />;
  }
  return <AppShell />;
}

function RouteFallback() {
  const { t } = useTranslation();
  return <LoadingState label={t('common.loading')} />;
}

export function App() {
  return (
    <AuthProvider>
      <Suspense fallback={<RouteFallback />}>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route element={<ProtectedShell />}>
          <Route index element={<SectionRoute section="dashboard"><DashboardPage /></SectionRoute>} />
          <Route path="butler" element={<SectionRoute section="butler"><ButlerPage /></SectionRoute>} />
          <Route path="projects" element={<SectionRoute section="projects"><ProjectListPage /></SectionRoute>} />
          <Route path="projects/:projectId" element={<SectionRoute section="projects"><ProjectDetailPage /></SectionRoute>} />
          <Route path="projects/:projectId/delivery" element={<SectionRoute section="projectsWrite"><DeliveryPage /></SectionRoute>} />
          <Route path="organization" element={<SectionRoute section="organization"><EmployeeListPage /></SectionRoute>} />
          <Route path="organization/manage" element={<SectionRoute section="organizationManage"><OrganizationPage /></SectionRoute>} />
          <Route path="organization/collaboration" element={<CollaborationRoute />} />
          <Route path="organization/employees/:employeeId" element={<SectionRoute section="organization"><EmployeeDetailPage /></SectionRoute>} />
          <Route path="governance/approvals" element={<SectionRoute section="governance"><ApprovalListPage /></SectionRoute>} />
          <Route path="governance/approvals/:approvalId" element={<SectionRoute section="approvalDetail"><ApprovalPage /></SectionRoute>} />
          <Route path="governance/action-center" element={<SectionRoute section="actionCenter"><ActionCenterPage /></SectionRoute>} />
          <Route path="governance/notifications" element={<SectionRoute section="notifications"><NotificationsPage /></SectionRoute>} />
          <Route path="governance/incidents" element={<SectionRoute section="incidents"><IncidentsPage /></SectionRoute>} />
          <Route path="governance/compliance" element={<SectionRoute section="compliance"><CompliancePage /></SectionRoute>} />
          <Route path="governance/security" element={<SectionRoute section="security"><GovernancePage /></SectionRoute>} />
          <Route path="governance/lifecycle" element={<SectionRoute section="lifecycle"><LifecyclePage /></SectionRoute>} />
          <Route path="messages" element={<MessagesRoute />} />
          <Route path="workflows" element={<SectionRoute section="workflows"><WorkflowsPage /></SectionRoute>} />
          <Route path="knowledge" element={<SectionRoute section="knowledge"><MemoryPage /></SectionRoute>} />
          <Route path="performance" element={<SectionRoute section="performance"><PerformancePage /></SectionRoute>} />
          <Route path="performance/actions" element={<SectionRoute section="performanceActions"><PerformanceActionsPage /></SectionRoute>} />
          <Route path="recruitment" element={<SectionRoute section="recruitment"><RecruitmentPage /></SectionRoute>} />
          <Route path="agent-governance" element={<SectionRoute section="agentGovernance"><AgentGovernancePage /></SectionRoute>} />
          <Route path="evaluations" element={<SectionRoute section="evaluations"><EvaluationPage /></SectionRoute>} />
          <Route path="budget" element={<SectionRoute section="budget"><BudgetPage /></SectionRoute>} />
          <Route path="budget/runtime" element={<SectionRoute section="runtimePolicy"><RuntimePolicyPage /></SectionRoute>} />
          <Route path="billing" element={<SectionRoute section="billing"><BillingPage /></SectionRoute>} />
          <Route path="models" element={<SectionRoute section="models"><ModelsPage /></SectionRoute>} />
          <Route path="journal" element={<SectionRoute section="journal"><JournalPage /></SectionRoute>} />
          <Route path="settings" element={<SectionRoute section="settings"><SettingsPage /></SectionRoute>} />
          {import.meta.env.DEV ? <Route path="dev/components" element={<SectionRoute section="development"><ComponentGalleryPage /></SectionRoute>} /> : null}
        </Route>
        {!import.meta.env.DEV ? <Route path="dev/components" element={
          <main id="main-content">
            <ContentContainer>
              <PageHeader title="Component gallery unavailable" description="This gallery is available only in development builds." />
            </ContentContainer>
          </main>
        } /> : null}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
      </Suspense>
    </AuthProvider>
  );
}
