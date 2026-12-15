/**
 * Pharmacy ERP — Central Application Router
 *
 * Configured using React Router v7 createBrowserRouter.
 * Follows STRUCTURE.md: routes/router.tsx.
 *
 * Route gates (contracts/FRONTEND.md §2 and §4):
 * - Branches read → every role, both runtimes (writes gated on Cloud + Admin).
 * - Employees & User Accounts reads → Admin role with user:admin scope, both
 *   runtimes (writes gated on Cloud inside the pages).
 * - Catalog and inventory reads → every role, both runtimes.
 * - Branch device enrollment → public (POST /api/v1/branch-enrollment is a
 *   public endpoint on the Cloud runtime per openapi.erp.yaml &
 *   contracts/FRONTEND.md §2).
 */

import { createBrowserRouter, type RouteObject } from 'react-router-dom';
import { LocalNodeBootGuard } from './LocalNodeBootGuard';
import { ProtectedRoute } from './ProtectedRoute';
import { PublicOnlyRoute } from './PublicOnlyRoute';
import { RoleGate } from './RoleGate';
import { RuntimeGate } from './RuntimeGate';
import { ScopeGate } from './ScopeGate';
import { StageGate } from './StageGate';
import {
  PATHS,
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
  buildSalesReturnDetailPath,
} from './paths';
import { RouteTitle } from '../layouts/RouteTitle';
import { AppShell } from '../layouts/AppShell';
import { LoginPage } from '../features/auth/pages/LoginPage';
import { ChangePasswordPage } from '../features/auth/pages/ChangePasswordPage';
import { DashboardPage } from '../features/dashboard/pages/DashboardPage';
import { BranchesPage } from '../features/branches/pages/BranchesPage';
import { ActivateBranchPage } from '../features/branches/pages/ActivateBranchPage';
import { BranchEnrollmentPage } from '../features/branches/pages/BranchEnrollmentPage';
import { EmployeesPage } from '../features/employees/pages/EmployeesPage';
import { UsersPage } from '../features/users/pages/UsersPage';
import { ProductsPage } from '../features/products/pages/ProductsPage';
import { InventoryPage } from '../features/inventory/pages/InventoryPage';
import { SalesOrdersPage } from '../features/sales/pages/SalesOrdersPage';
import { SalesOrderDetailPage } from '../features/sales/pages/SalesOrderDetailPage';
import { SalesInvoicesPage } from '../features/sales/pages/SalesInvoicesPage';
import { SalesInvoiceDetailPage } from '../features/sales/pages/SalesInvoiceDetailPage';
import { SalesReturnsPage } from '../features/sales/pages/SalesReturnsPage';
import { SalesReturnDetailPage } from '../features/sales/pages/SalesReturnDetailPage';
import { RouteErrorPage } from '../features/errors/pages/RouteErrorPage';
import { ForbiddenPage } from '../features/errors/pages/ForbiddenPage';
import { NotFoundPage } from '../features/errors/pages/NotFoundPage';
import type { PermissionScope, Role, RuntimeMode } from '../types/api';

const ADMIN_ONLY: readonly Role[] = ['Admin'];
const ALL_ROLES: readonly Role[] = ['Admin', 'Pharmacist', 'Cashier'];
const BOTH_RUNTIMES: readonly RuntimeMode[] = ['Cloud', 'BranchLocal'];
const USER_ADMIN_SCOPE: readonly PermissionScope[] = ['user:admin'];
const INVENTORY_READ_SCOPE: readonly PermissionScope[] = ['inventory:read'];
const SALES_READ_SCOPE: readonly PermissionScope[] = ['sales:read'];

const pages: RouteObject[] = [
  {
    path: PATHS.LOGIN,
    element: (
      <LocalNodeBootGuard>
        <PublicOnlyRoute>
          <LoginPage activateBranchPath={PATHS.ACTIVATE_BRANCH} />
        </PublicOnlyRoute>
      </LocalNodeBootGuard>
    ),
  },
  {
    path: PATHS.ACTIVATE_BRANCH,
    element: (
      <ActivateBranchPage loginPath={PATHS.LOGIN} homePath={PATHS.HOME} />
    ),
  },
  {
    path: PATHS.BRANCH_ENROLLMENT,
    element: (
      <BranchEnrollmentPage homePath={PATHS.HOME} loginPath={PATHS.LOGIN} />
    ),
  },
  {
    element: (
      <LocalNodeBootGuard>
        <ProtectedRoute>
          <AppShell />
        </ProtectedRoute>
      </LocalNodeBootGuard>
    ),
    children: [
      {
        path: PATHS.HOME,
        element: (
          <DashboardPage
            inventoryPath={PATHS.INVENTORY}
            salesOrdersPath={PATHS.SALES_ORDERS}
            salesReturnsPath={PATHS.SALES_RETURNS}
            salesInvoicesPath={PATHS.SALES_INVOICES}
            productsPath={PATHS.PRODUCTS}
          />
        ),
      },
      {
        path: PATHS.CHANGE_PASSWORD,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <ChangePasswordPage loginPath={PATHS.LOGIN} />
            </RuntimeGate>
          </RoleGate>
        ),
      },
      {
        path: PATHS.BRANCHES,
        element: (
          <RoleGate allowedRoles={ALL_ROLES}>
            <RuntimeGate allowedRuntimes={BOTH_RUNTIMES}>
              <BranchesPage />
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
                <EmployeesPage />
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
                <UsersPage />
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
                <ProductsPage />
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
                <InventoryPage />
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
                  <SalesOrdersPage
                    ordersPath={PATHS.SALES_ORDERS}
                    buildOrderDetailPath={buildSalesOrderDetailPath}
                    buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                  />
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
                  <SalesOrderDetailPage
                    ordersPath={PATHS.SALES_ORDERS}
                    buildOrderDetailPath={buildSalesOrderDetailPath}
                    buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                  />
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
                  <SalesInvoicesPage
                    invoicesPath={PATHS.SALES_INVOICES}
                    buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                    returnsPath={PATHS.SALES_RETURNS}
                  />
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
                  <SalesInvoiceDetailPage
                    invoicesPath={PATHS.SALES_INVOICES}
                    returnsPath={PATHS.SALES_RETURNS}
                    buildOrderDetailPath={buildSalesOrderDetailPath}
                  />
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
                  <SalesReturnsPage
                    returnsPath={PATHS.SALES_RETURNS}
                    buildReturnDetailPath={buildSalesReturnDetailPath}
                    invoicesPath={PATHS.SALES_INVOICES}
                    buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                  />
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
                  <SalesReturnDetailPage
                    returnsPath={PATHS.SALES_RETURNS}
                    buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
                  />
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
