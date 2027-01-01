import type { ReactNode } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { ThemeProvider } from './core/theme';
import { ApiError } from './core/lib/api';
import { AuthProvider, useAuth } from './core/lib/auth';
import { TenantProvider } from './core/lib/tenant';
import { CorePermissions } from './core/lib/permissions';
import { Layout } from './core/components/Layout';
import { Spinner } from './core/components/ui';
import { LandingPage } from './public/LandingPage';
import { ChatFileUploadPage } from './public/ChatFileUploadPage';
import {
  ChangePasswordPage,
  ForbiddenPage,
  LoginPage,
  NotFoundPage,
  ResetPasswordPage,
  UnlinkedAccountPage
} from './core/pages/AuthPages';
import { DashboardPage, SearchPage } from './core/pages/DashboardPage';
import { TenantsPage } from './core/pages/TenantsPage';
import { PartnerDetailPage, PartnersPage } from './core/pages/PartnersPage';
import { ChartOfAccountsPage } from './core/pages/ChartOfAccountsPage';
import { RegulatoryPage } from './core/pages/RegulatoryPage';
import { UsersAndRolesPage } from './core/pages/UsersAndRolesPage';
import {
  AuditLogPage,
  DesignPreviewPage,
  HelpPage,
  McpAccessPage,
  McpCallsPage
} from './core/pages/AuditAndMcpPages';
import { AiAssistantPage } from './core/pages/AiAssistantPage';
import { AiSettingsPage } from './core/pages/AiSettingsPage';
import { useDesktopEnterNavigation } from './core/lib/keyboard';
import { registeredModules } from './modules';

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Zahtjevi koji vrate 4xx se ne ponavljaju; mreža i 5xx dobijaju dva pokušaja (skill-neapp §5)
      retry: (failureCount, error) => {
        if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
          return false;
        }
        return failureCount < 2;
      },
      refetchOnWindowFocus: false
    }
  }
});

function WorkspaceGuard({
  permissions,
  children
}: {
  permissions?: string[];
  children: ReactNode;
}) {
  const { user, isLoading, hasAnyPermission } = useAuth();

  if (isLoading) {
    return (
      <div className="flex min-h-screen items-center justify-center bg-ground">
        <Spinner />
      </div>
    );
  }

  if (!user) return <Navigate to="/prijava" replace />;
  if (!user.isLinkedToProfile) return <UnlinkedAccountPage />;
  if (user.mustChangePassword) return <Navigate to="/promjena-lozinke" replace />;

  if (permissions && permissions.length > 0 && !hasAnyPermission(...permissions)) {
    return (
      <Layout>
        <ForbiddenPage />
      </Layout>
    );
  }

  return <Layout>{children}</Layout>;
}

function PasswordChangeGuard({ children }: { children: ReactNode }) {
  const { user, isLoading } = useAuth();
  if (isLoading) return <Spinner />;
  if (!user) return <Navigate to="/prijava" replace />;
  return <>{children}</>;
}

export function App() {
  useDesktopEnterNavigation();
  const publicModuleRoutes = registeredModules.flatMap((m) => m.publicRoutes ?? []);
  const workspaceModuleRoutes = registeredModules.flatMap((m) => m.routes);

  return (
    <QueryClientProvider client={queryClient}>
      <ThemeProvider>
        <AuthProvider>
          <TenantProvider>
            <BrowserRouter>
              <Routes>
                {/* Javne rute bez prijave */}
                <Route path="/" element={<LandingPage />} />
                <Route path="/prijava" element={<LoginPage />} />
                <Route path="/reset-lozinke" element={<ResetPasswordPage />} />
                <Route path="/ucitaj-fajl/:token" element={<ChatFileUploadPage />} />
                <Route
                  path="/promjena-lozinke"
                  element={
                    <PasswordChangeGuard>
                      <ChangePasswordPage />
                    </PasswordChangeGuard>
                  }
                />
                {publicModuleRoutes.map((r) => (
                  <Route key={r.path} path={r.path} element={r.element} />
                ))}

                {/* Zaštićene Workspace rute */}
                <Route path="/app" element={<WorkspaceGuard><DashboardPage /></WorkspaceGuard>} />
                <Route path="/ai-asistent" element={<WorkspaceGuard><AiAssistantPage /></WorkspaceGuard>} />
                <Route path="/pretraga" element={<WorkspaceGuard><SearchPage /></WorkspaceGuard>} />
                <Route
                  path="/firme"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead]}>
                      <TenantsPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/partneri"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead]}>
                      <PartnersPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/partneri/:partnerId"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead]}>
                      <PartnerDetailPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/kontni-plan"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead]}>
                      <ChartOfAccountsPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/regulatorni-registar"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.RegulatoryAllRead]}>
                      <RegulatoryPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/administracija"
                  element={
                    <WorkspaceGuard
                      permissions={[
                        CorePermissions.AdminUsersRead,
                        CorePermissions.AdminOwnUsersRead,
                        CorePermissions.AdminRolesRead
                      ]}
                    >
                      <UsersAndRolesPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/ai-postavke"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.AdminUsersWrite]}>
                      <AiSettingsPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/revizijski-log"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.AuditAllRead]}>
                      <AuditLogPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/mcp-pristup"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.McpUse]}>
                      <McpAccessPage />
                    </WorkspaceGuard>
                  }
                />
                <Route
                  path="/mcp-pozivi"
                  element={
                    <WorkspaceGuard permissions={[CorePermissions.AuditAllRead]}>
                      <McpCallsPage />
                    </WorkspaceGuard>
                  }
                />
                <Route path="/pomoc" element={<WorkspaceGuard><HelpPage /></WorkspaceGuard>} />
                {import.meta.env.DEV && (
                  <Route path="/dizajn" element={<WorkspaceGuard><DesignPreviewPage /></WorkspaceGuard>} />
                )}

                {/* Dinamičke rute registrovanih modula */}
                {workspaceModuleRoutes.map((r) => (
                  <Route key={r.path} path={r.path} element={<WorkspaceGuard>{r.element}</WorkspaceGuard>} />
                ))}

                <Route path="*" element={<WorkspaceGuard><NotFoundPage /></WorkspaceGuard>} />
              </Routes>
            </BrowserRouter>
          </TenantProvider>
        </AuthProvider>
      </ThemeProvider>
    </QueryClientProvider>
  );
}
