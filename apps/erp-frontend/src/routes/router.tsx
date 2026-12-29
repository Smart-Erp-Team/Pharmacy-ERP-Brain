/**
 * Pharmacy ERP — Central Application Router
 *
 * Configured using React Router v7 createBrowserRouter.
 * Follows STRUCTURE.md: routes/router.tsx.
 *
 * Route gates (contracts/FRONTEND.md §2 and §4):
 * - Root entry (`/`) → runtime-aware via RootEntryRoute (public LandingPage
 *   for unauthenticated Cloud visitors, BranchLocal boot guard, or AppShell +
 *   DashboardPage for authenticated sessions).
 * - Branches read → every role, both runtimes (writes gated on Cloud + Admin).
 * - Employees & User Accounts reads → Admin role with user:admin scope, both
 *   runtimes (writes gated on Cloud inside the pages).
 * - Catalog and inventory reads → every role, both runtimes.
 * - Branch device enrollment → public (POST /api/v1/branch-enrollment is a
 *   public endpoint on the Cloud runtime per openapi.erp.yaml &
 *   contracts/FRONTEND.md §2).
 */

import { Suspense, type ReactNode } from 'react';
import {
  Navigate,
  createBrowserRouter,
  type RouteObject,
} from 'react-router-dom';
import {
  ActivateBranchPage,
  AiInsightsPage,
  AuditAndSettingsPage,
  BranchEnrollmentPage,
  BranchesPage,
  ChangePasswordPage,
  DashboardPage,
  EmployeesPage,
  InventoryPage,
  LoginPage,
  ProductsPage,
  SalesHubPage,
  SalesInvoiceDetailPage,
  SalesOrderDetailPage,
  SalesReturnDetailPage,
  TeamAndBranchesPage,
  UsersPage,
} from './lazyPages';
import { LocalNodeBootGuard } from './LocalNodeBootGuard';
import { PublicOnlyRoute } from './PublicOnlyRoute';
import { RootEntryRoute } from './RootEntryRoute';
import { RoleGate } from './RoleGate';
import { RuntimeGate } from './RuntimeGate';
import { SalesOrdersRoute } from './SalesOrdersRoute';
import { ScopeGate } from './ScopeGate';
import { SessionLoading } from './SessionLoading';
import { StageGate } from './StageGate';
import {
  PATHS,
  ROUTE_ALIASES,
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
  buildSalesReturnDetailPath,
  resolvePostLoginPath,
  resolveRedirectPath,
} from './paths';
import { RouteTitle } from '../layouts/RouteTitle';
import { RouteErrorPage } from '../features/errors/pages/RouteErrorPage';
import { ForbiddenPage } from '../features/errors/pages/ForbiddenPage';
import { NotFoundPage } from '../features/errors/pages/NotFoundPage';
import type { PermissionScope, Role, RuntimeMode } from '../types/api';

const workspaceFallback = (
  <div
    role="status"
    className="text-body-sm text-text-secondary py-12 text-center"
  >
    Loading…
  </div>
);

const withPageSuspense = (element: ReactNode): ReactNode => (
  <Suspense fallback={<SessionLoading />}>{element}</Suspense>
);

const withWorkspaceSuspense = (element: ReactNode): ReactNode => (
  <Suspense fallback={workspaceFallback}>{element}</Suspense>
);

const ADMIN_ONLY: readonly Role[] = ['Admin'];
const ADMIN_AND_PHARMACIST: readonly Role[] = ['Admin', 'Pharmacist'];
const ALL_ROLES: readonly Role[] = ['Admin', 'Pharmacist', 'Cashier'];
const CLOUD_ONLY: readonly RuntimeMode[] = ['Cloud'];
const BOTH_RUNTIMES: readonly RuntimeMode[] = ['Cloud', 'BranchLocal'];
const USER_ADMIN_SCOPE: readonly PermissionScope[] = ['user:admin'];
const INVENTORY_READ_SCOPE: readonly PermissionScope[] = ['inventory:read'];
const SALES_READ_SCOPE: readonly PermissionScope[] = ['sales:read'];

const aliasRoutes: RouteObject[] = ROUTE_ALIASES.map(({ from, to }) => ({
  path: from,
  element: <Navigate to={to} replace />,
}));

const pages: RouteObject[] = [
  ...aliasRoutes,
  {
    path: PATHS.LOGIN,
    element: (
      <LocalNodeBootGuard>
        <PublicOnlyRoute>
          {withPageSuspense(
            <LoginPage
              activateBranchPath={PATHS.ACTIVATE_BRANCH}
              homePath={PATHS.HOME}
              resolveDestination={(state, context) =>
                context
                  ? resolvePostLoginPath(state, context)
                  : resolveRedirectPath(state)
              }
            />
          )}
        </PublicOnlyRoute>
      </LocalNodeBootGuard>
    ),
  },
  {
    path: PATHS.ACTIVATE_BRANCH,
    element: withPageSuspense(
      <ActivateBranchPage loginPath={PATHS.LOGIN} homePath={PATHS.HOME} />
    ),
  },
  {
    path: PATHS.BRANCH_ENROLLMENT,
    element: withPageSuspense(
      <BranchEnrollmentPage homePath={PATHS.HOME} loginPath={PATHS.LOGIN} />
    ),
  },
  {
    element: <RootEntryRoute />,
    children: [
      {
        path: PATHS.HOME,
        element: withWorkspaceSuspense(
          <DashboardPage
            inventoryPath={PATHS.INVENTORY}
            salesOrdersPath={PATHS.SALES_ORDERS}
            salesReturnsPath={PATHS.SALES_RETURNS}
            salesInvoicesPath={PATHS.SALES_INVOICES}
            productsPath={PATHS.PRODUCTS}
            employeesPath={`${PATHS.TEAM}?action=add-staff`}
            auditPath={PATHS.AUDIT}
            aiPath={PATHS.AI}
          />
        ),
      },
      {
        path: PATHS.CHANGE_PASSWORD,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              {withWorkspaceSuspense(
                <ChangePasswordPage loginPath={PATHS.LOGIN} />
              )}
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.BRANCHES,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              {withWorkspaceSuspense(<BranchesPage />)}
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.EMPLOYEES,
        element: (
          <RoleGate allowedRoles={ADMIN_ONLY}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <ScopeGate requiredScopes={USER_ADMIN_SCOPE}>
                {withWorkspaceSuspense(<EmployeesPage />)}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.USERS,
        element: (
          <RoleGate allowedRoles={ADMIN_ONLY}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <ScopeGate requiredScopes={USER_ADMIN_SCOPE}>
                {withWorkspaceSuspense(<UsersPage />)}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.TEAM,
        element: (
          <RoleGate allowedRoles={ADMIN_ONLY}>
            <RuntimeGate allowedRuntimes={CLOUD_ONLY}>
              <ScopeGate requiredScopes={USER_ADMIN_SCOPE}>
                {withWorkspaceSuspense(<TeamAndBranchesPage />)}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.AUDIT,
        element: (
          <RoleGate allowedRoles={ADMIN_AND_PHARMACIST}>
            <RuntimeGate allowedRuntimes={CLOUD_ONLY}>
              <ScopeGate requiredScopes={INVENTORY_READ_SCOPE}>
                {withWorkspaceSuspense(
                  <AuditAndSettingsPage aiPath={PATHS.AI} />
                )}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.AI,
        element: (
          <RoleGate allowedRoles={ADMIN_AND_PHARMACIST}>
            <RuntimeGate allowedRuntimes={CLOUD_ONLY}>
              <ScopeGate requiredScopes={INVENTORY_READ_SCOPE}>
                {withWorkspaceSuspense(
                  <AiInsightsPage productsPath={PATHS.PRODUCTS} />
                )}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.PRODUCTS,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <ScopeGate requiredScopes={INVENTORY_READ_SCOPE}>
                {withWorkspaceSuspense(
                  <ProductsPage inventoryPath={PATHS.INVENTORY} />
                )}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.INVENTORY,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <ScopeGate requiredScopes={INVENTORY_READ_SCOPE}>
                {withWorkspaceSuspense(
                  <InventoryPage productsPath={PATHS.PRODUCTS} />
                )}
              </ScopeGate>
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.SALES_ORDERS,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(<SalesOrdersRoute />)}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.SALES_ORDER_DETAIL,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(
                    <SalesOrderDetailPage
                      ordersPath={PATHS.SALES_ORDERS}
                      invoicesPath={PATHS.SALES_INVOICES}
                      buildOrderDetailPath={buildSalesOrderDetailPath}
                      buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                    />
                  )}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.SALES_INVOICES,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(
                    <SalesHubPage
                      defaultTab="completed"
                      ordersPath={PATHS.SALES_ORDERS}
                      invoicesPath={PATHS.SALES_INVOICES}
                      returnsPath={PATHS.SALES_RETURNS}
                      buildOrderDetailPath={buildSalesOrderDetailPath}
                      buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                      buildReturnDetailPath={buildSalesReturnDetailPath}
                    />
                  )}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.SALES_INVOICE_DETAIL,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(
                    <SalesInvoiceDetailPage
                      invoicesPath={PATHS.SALES_INVOICES}
                      returnsPath={PATHS.SALES_RETURNS}
                      buildOrderDetailPath={buildSalesOrderDetailPath}
                    />
                  )}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.SALES_RETURNS,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(
                    <SalesHubPage
                      defaultTab="returns"
                      ordersPath={PATHS.SALES_ORDERS}
                      invoicesPath={PATHS.SALES_INVOICES}
                      returnsPath={PATHS.SALES_RETURNS}
                      buildOrderDetailPath={buildSalesOrderDetailPath}
                      buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                      buildReturnDetailPath={buildSalesReturnDetailPath}
                    />
                  )}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.SALES_RETURN_DETAIL,
        element: (
          <StageGate minStage={2} homePath={PATHS.HOME}>
            <RoleGate allowedRoles={ALL_ROLES}>
              <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
                <ScopeGate requiredScopes={SALES_READ_SCOPE}>
                  {withWorkspaceSuspense(
                    <SalesReturnDetailPage
                      returnsPath={PATHS.SALES_RETURNS}
                      buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                    />
                  )}
                </ScopeGate>
              </RuntimeGate>
            </RoleGate>
          </StageGate>
        ),
      },
      {
        path: PATHS.FORBIDDEN,
        element: <ForbiddenPage homePath={PATHS.HOME} />,
      },
      {
        path: '*',
        element: <NotFoundPage homePath={PATHS.HOME} />,
      },
    ],
  },
];

export const routes: RouteObject[] = [
  {
    element: <RouteTitle />,
    errorElement: <RouteErrorPage homePath={PATHS.HOME} />,
    children: pages,
  },
];

export const router = createBrowserRouter(routes);
