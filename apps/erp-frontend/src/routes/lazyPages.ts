import { lazy } from 'react';

export const AppShell = lazy(() =>
  import('../layouts/AppShell').then((m) => ({ default: m.AppShell }))
);
export const LandingPage = lazy(
  () => import('../features/landing/pages/LandingPage')
);
export const LoginPage = lazy(() => import('../features/auth/pages/LoginPage'));
export const ChangePasswordPage = lazy(() =>
  import('../features/auth/pages/ChangePasswordPage').then((m) => ({
    default: m.ChangePasswordPage,
  }))
);
export const DashboardPage = lazy(() =>
  import('../features/dashboard/pages/DashboardPage').then((m) => ({
    default: m.DashboardPage,
  }))
);
export const BranchesPage = lazy(() =>
  import('../features/branches/pages/BranchesPage').then((m) => ({
    default: m.BranchesPage,
  }))
);
export const ActivateBranchPage = lazy(() =>
  import('../features/branches/pages/ActivateBranchPage').then((m) => ({
    default: m.ActivateBranchPage,
  }))
);
export const BranchEnrollmentPage = lazy(() =>
  import('../features/branches/pages/BranchEnrollmentPage').then((m) => ({
    default: m.BranchEnrollmentPage,
  }))
);
export const EmployeesPage = lazy(() =>
  import('../features/employees/pages/EmployeesPage').then((m) => ({
    default: m.EmployeesPage,
  }))
);
export const UsersPage = lazy(() =>
  import('../features/users/pages/UsersPage').then((m) => ({
    default: m.UsersPage,
  }))
);
export const TeamAndBranchesPage = lazy(() =>
  import('../features/users/pages/TeamAndBranchesPage').then((m) => ({
    default: m.TeamAndBranchesPage,
  }))
);
export const AuditAndSettingsPage = lazy(() =>
  import('../features/audit/pages/AuditAndSettingsPage').then((m) => ({
    default: m.AuditAndSettingsPage,
  }))
);
export const AiInsightsPage = lazy(() =>
  import('../features/ai/pages/AiInsightsPage').then((m) => ({
    default: m.AiInsightsPage,
  }))
);
export const ProductsPage = lazy(() =>
  import('../features/products/pages/ProductsPage').then((m) => ({
    default: m.ProductsPage,
  }))
);
export const InventoryPage = lazy(() =>
  import('../features/inventory/pages/InventoryPage').then((m) => ({
    default: m.InventoryPage,
  }))
);
export const SalesOrdersPage = lazy(() =>
  import('../features/sales/pages/SalesOrdersPage').then((m) => ({
    default: m.SalesOrdersPage,
  }))
);
export const SalesOrderDetailPage = lazy(() =>
  import('../features/sales/pages/SalesOrderDetailPage').then((m) => ({
    default: m.SalesOrderDetailPage,
  }))
);
export const SalesHubPage = lazy(() =>
  import('../features/sales/pages/SalesHubPage').then((m) => ({
    default: m.SalesHubPage,
  }))
);
export const SalesInvoicesPage = lazy(() =>
  import('../features/sales/pages/SalesInvoicesPage').then((m) => ({
    default: m.SalesInvoicesPage,
  }))
);
export const SalesInvoiceDetailPage = lazy(() =>
  import('../features/sales/pages/SalesInvoiceDetailPage').then((m) => ({
    default: m.SalesInvoiceDetailPage,
  }))
);
export const SalesReturnsPage = lazy(() =>
  import('../features/sales/pages/SalesReturnsPage').then((m) => ({
    default: m.SalesReturnsPage,
  }))
);
export const SalesReturnDetailPage = lazy(() =>
  import('../features/sales/pages/SalesReturnDetailPage').then((m) => ({
    default: m.SalesReturnDetailPage,
  }))
);
