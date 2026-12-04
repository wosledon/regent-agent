import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AuthProvider } from './AuthProvider';
import { useAuth } from './useAuth';
import { AppShell } from './AppShell';
import { ComponentGalleryPage, EmptyState, ErrorState, LoadingState, buildLoginPath } from '@regent/ui-shared';
import type { ReactNode } from 'react';
import { LocalizedPermissionDenied } from '../features/common/LocalizedPermissionDenied';
import { canAccessTenantSection, canReadChat, canReadCollaboration, getTenantAccess, type TenantSection } from './accessPolicy';
import { LoginPage } from '../pages/LoginPage';
import { SettingsPage } from '../pages/SettingsPage';
import { DashboardPage } from '../features/dashboard/DashboardPage';
import { ButlerPage } from '../features/butler/ButlerPage';
import { ProjectListPage } from '../features/projects/ProjectListPage';
import { ProjectDetailPage } from '../features/projects/ProjectDetailPage';
import { DeliveryPage } from '../features/projects/DeliveryPage';
import { EmployeeListPage } from '../features/organization/EmployeeListPage';
import { OrganizationPage } from '../features/organization/OrganizationPage';
import { EmployeeDetailPage } from '../features/organization/EmployeeDetailPage';
import { CollaborationPage } from '../features/collaboration/CollaborationPage';
import { ApprovalListPage } from '../features/governance/ApprovalListPage';
import { ApprovalPage } from '../features/governance/ApprovalPage';
import { ActionCenterPage } from '../features/governance/ActionCenterPage';
import { CompliancePage } from '../features/governance/CompliancePage';
import { GovernancePage } from '../features/governance/GovernancePage';
import { LifecyclePage } from '../features/governance/LifecyclePage';
import { IncidentsPage } from '../features/governance/IncidentsPage';
import { NotificationsPage } from '../features/governance/NotificationsPage';
import { MessagesPage } from '../features/chat/MessagesPage';
import { WorkflowsPage } from '../features/workflows/WorkflowsPage';
import { MemoryPage } from '../features/memory/MemoryPage';
import { PerformancePage } from '../features/performance/PerformancePage';
import { PerformanceActionsPage } from '../features/performance/PerformanceActionsPage';
import { RecruitmentPage } from '../features/performance/RecruitmentPage';
import { AgentGovernancePage } from '../features/agents/AgentGovernancePage';
import { EvaluationPage } from '../features/evaluation/EvaluationPage';
import { BudgetPage } from '../features/budget/BudgetPage';
import { BillingPage } from '../features/billing/BillingPage';
import { RuntimePolicyPage } from '../features/budget/RuntimePolicyPage';
import { ModelsPage } from '../features/models/ModelsPage';
import { JournalPage } from '../features/journal/JournalPage';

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

export function App() {
  return (
    <AuthProvider>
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
          <EmptyState title="Component gallery unavailable" description="This gallery is available only in development builds." />
        } /> : null}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </AuthProvider>
  );
}
