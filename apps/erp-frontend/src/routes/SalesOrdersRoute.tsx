import { Navigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { SalesOrdersPage } from './lazyPages';
import {
  PATHS,
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
} from './paths';

/**
 * Guards direct navigation to `/sales-orders` (POS) in Cloud mode by
 * redirecting cleanly to `/sales-invoices` (`Sales & Returns`), preventing
 * exposure of the legacy Cloud Sales Orders view with a mismatched "POS" title.
 */
export function SalesOrdersRoute() {
  const { runtime, activeNode } = useAuth();

  if (runtime === 'Cloud' || activeNode === 'cloud') {
    return <Navigate to={PATHS.SALES_INVOICES} replace />;
  }

  return (
    <SalesOrdersPage
      ordersPath={PATHS.SALES_ORDERS}
      buildOrderDetailPath={buildSalesOrderDetailPath}
      buildInvoiceDetailPath={buildSalesInvoiceDetailPath}
    />
  );
}
