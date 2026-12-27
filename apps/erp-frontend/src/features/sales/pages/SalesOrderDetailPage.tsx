import { useEffect, useMemo } from 'react';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import {
  useHistoryBranchLabels,
  useSalesBranches,
} from '../hooks/useSalesBranches';
import { ArrowLeft } from 'lucide-react';
import {
  Link,
  useLocation,
  useParams,
  useSearchParams,
} from 'react-router-dom';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { canWriteSalesOrders } from '../../../lib/auth/permissions';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { readDetailReturnContext } from '../../../lib/navigationState';
import { OrderCheckoutWorkspace } from '../components/checkout/OrderCheckoutWorkspace';
import { OrderDetailStateView } from '../components/orders/OrderDetailStateView';
import { OrderStatusBadge } from '../components/orders/OrderStatusBadge';
import { useSalesOrderQuery } from '../hooks/useSalesOrders';
import { buildBranchLookup } from '../schemas/salesOrderSchema';

export interface SalesOrderDetailPageProps {
  ordersPath: string;
  invoicesPath?: string;
  buildOrderDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesOrderDetailPage({
  ordersPath,
  invoicesPath,
  buildInvoiceDetailPath,
}: SalesOrderDetailPageProps) {
  const { id } = useParams<{ id: string }>();
  const location = useLocation();
  const [searchParams, setSearchParams] = useSearchParams();
  const wantsAutoCheckout = searchParams.get('checkout') === '1';
  const returnContext = readDetailReturnContext(location.state);
  const {
    branches,
    directoryReady,
    access: {
      currentUser,
      runtime,
      scopes,
      canRead,
      canAccessBranch,
      writeBranchId,
    },
  } = useSalesBranches();

  const canWrite = canWriteSalesOrders(runtime, scopes);
  const orderQuery = useSalesOrderQuery(id, { enabled: canRead });
  const showSkeleton = useDelayedLoading(orderQuery.isPending);
  const branchLookup = useMemo(() => buildBranchLookup(branches), [branches]);
  const branchNameById = useHistoryBranchLabels(
    branchLookup.nameById,
    directoryReady,
    orderQuery.data ? [orderQuery.data] : undefined
  );

  const loadedOrderId = orderQuery.data?.sales_order_id;
  useEffect(() => {
    if (!wantsAutoCheckout || !loadedOrderId) {
      return;
    }
    const nextParams = new URLSearchParams(searchParams);
    nextParams.delete('checkout');
    setSearchParams(nextParams, { replace: true });
  }, [loadedOrderId, searchParams, setSearchParams, wantsAutoCheckout]);

  const isCloud = runtime === 'Cloud';
  const fallbackBackPath = isCloud ? (invoicesPath ?? ordersPath) : ordersPath;
  const fallbackBackLabel = isCloud ? 'Back to Sales & Returns' : 'Back to POS';
  const stateBackPath = returnContext?.returnTo ?? fallbackBackPath;
  const stateBackLabel = returnContext?.returnLabel ?? fallbackBackLabel;

  if (!canRead) {
    return (
      <OrderDetailStateView
        mode="denied"
        ordersPath={stateBackPath}
        backLabel={stateBackLabel}
      />
    );
  }
  if (orderQuery.data && !canAccessBranch(orderQuery.data.branch_id)) {
    return (
      <OrderDetailStateView
        mode="denied-branch"
        ordersPath={stateBackPath}
        backLabel={stateBackLabel}
      />
    );
  }
  if (!id) {
    return (
      <OrderDetailStateView
        mode="missing-id"
        ordersPath={stateBackPath}
        backLabel={stateBackLabel}
      />
    );
  }
  if (orderQuery.isPending) {
    return showSkeleton ? (
      <OrderDetailStateView
        mode="loading"
        ordersPath={stateBackPath}
        backLabel={stateBackLabel}
      />
    ) : (
      <div aria-busy="true" className="min-h-[320px]" />
    );
  }
  if (orderQuery.isError) {
    return (
      <OrderDetailStateView
        mode="error"
        ordersPath={stateBackPath}
        backLabel={stateBackLabel}
        error={orderQuery.error}
        onRetry={() => void orderQuery.refetch()}
      />
    );
  }

  const order = orderQuery.data;
  const isOrderBranchActive =
    !directoryReady ||
    branchLookup.active.some((branch) => branch.branch_id === order.branch_id);
  const branchLabel =
    branchNameById.get(order.branch_id) ??
    formatFallbackEntityLabel('branch', order.branch_id).label;
  const isHeldOrCancelled =
    order.order_status === 'DRAFT' || order.order_status === 'CANCELLED';
  const defaultBackPath = isCloud
    ? isHeldOrCancelled
      ? `${invoicesPath ?? ordersPath}?tab=held`
      : (invoicesPath ?? ordersPath)
    : ordersPath;
  const backToPath = returnContext?.returnTo ?? defaultBackPath;
  const backLabel = returnContext?.returnLabel ?? fallbackBackLabel;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales"
        title={order.order_no}
        copyLabel="order number"
        status={<OrderStatusBadge status={order.order_status} />}
        description={`Currency: ${order.currency_code}`}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {canWrite && order.order_status === 'COMPLETED' ? (
              <Link
                to={ordersPath}
                className={buttonVariants({ variant: 'primary' })}
              >
                New Sale
              </Link>
            ) : null}
            <Link
              to={backToPath}
              className={buttonVariants({ variant: 'secondary' })}
            >
              <ArrowLeft className="h-4 w-4" aria-hidden="true" />
              {backLabel}
            </Link>
          </div>
        }
      />

      <OrderCheckoutWorkspace
        key={[
          currentUser?.user_id,
          runtime,
          writeBranchId,
          canWrite,
          order.sales_order_id,
        ].join(':')}
        order={order}
        branchLabel={branchLabel}
        runtime={runtime}
        isBranchActive={isOrderBranchActive}
        canWrite={
          canWrite &&
          Boolean(writeBranchId) &&
          order.branch_id === writeBranchId &&
          isOrderBranchActive
        }
        autoOpenCheckout={wantsAutoCheckout}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        onRefetchOrder={() => void orderQuery.refetch()}
      />
    </div>
  );
}
