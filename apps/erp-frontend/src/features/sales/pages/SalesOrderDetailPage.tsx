import { useSalesAccess } from '../hooks/useSalesBranches';
import { ArrowLeft } from 'lucide-react';
import { Link, useParams } from 'react-router-dom';
import { PageHeading } from '../../../components/ui/PageHeading';
import { canWriteSalesOrders } from '../../../lib/auth/permissions';
import { useAllBranchesQuery } from '../../branches';
import { OrderCheckoutWorkspace } from '../components/checkout/OrderCheckoutWorkspace';
import { OrderDetailStateView } from '../components/orders/OrderDetailStateView';
import { OrderStatusBadge } from '../components/orders/OrderStatusBadge';
import { useSalesOrderQuery } from '../hooks/useSalesOrders';
import { buildBranchLookup } from '../schemas/salesOrderSchema';

export interface SalesOrderDetailPageProps {
  ordersPath: string;
  buildOrderDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesOrderDetailPage({
  ordersPath,
  buildInvoiceDetailPath,
}: SalesOrderDetailPageProps) {
  const { id } = useParams<{ id: string }>();
  const { runtime, scopes, canRead, canAccessBranch, initialBranch } =
    useSalesAccess();

  const canWrite = canWriteSalesOrders(runtime, scopes);
  const orderQuery = useSalesOrderQuery(id, { enabled: canRead });
  const branchesQuery = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead }
  );

  if (
    !canRead ||
    (orderQuery.data && !canAccessBranch(orderQuery.data.branch_id))
  ) {
    return <OrderDetailStateView mode="denied" ordersPath={ordersPath} />;
  }
  if (!id) {
    return <OrderDetailStateView mode="missing-id" ordersPath={ordersPath} />;
  }
  if (orderQuery.isPending) {
    return <OrderDetailStateView mode="loading" ordersPath={ordersPath} />;
  }
  if (orderQuery.isError) {
    return (
      <OrderDetailStateView
        mode="error"
        ordersPath={ordersPath}
        error={orderQuery.error}
        onRetry={() => void orderQuery.refetch()}
      />
    );
  }

  const order = orderQuery.data;
  const branchLabel =
    buildBranchLookup(branchesQuery.data ?? []).nameById.get(order.branch_id) ??
    `Branch ${order.branch_id.slice(0, 8)}`;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales Orders"
        title={order.order_no}
        status={<OrderStatusBadge status={order.order_status} />}
        description={`Channel: ${order.channel} · Currency: ${order.currency_code}`}
        actions={
          <Link
            to={ordersPath}
            className="border-border-strong bg-surface text-text hover:bg-background text-body inline-flex min-h-9 items-center gap-2 rounded-sm border px-3.5 font-semibold"
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            Back to Sales Orders
          </Link>
        }
      />

      <OrderCheckoutWorkspace
        key={order.sales_order_id}
        order={order}
        branchLabel={branchLabel}
        runtime={runtime}
        canWrite={canWrite && order.branch_id === initialBranch}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        onRefetchOrder={() => void orderQuery.refetch()}
      />
    </div>
  );
}
