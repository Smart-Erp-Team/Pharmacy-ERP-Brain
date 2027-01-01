import { ArrowLeft } from 'lucide-react';
import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { PageHeading } from '../../../components/ui/PageHeading';
import { OrderCheckoutWorkspace } from '../components/checkout/OrderCheckoutWorkspace';
import { OrderDetailStateView } from '../components/orders/OrderDetailStateView';
import { OrderStatusBadge } from '../components/orders/OrderStatusBadge';
import { useSalesOrderDetail } from '../hooks/useSalesOrderDetail';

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
  const vm = useSalesOrderDetail(ordersPath, invoicesPath);
  const { orderQuery } = vm;

  if (!vm.canRead) {
    return (
      <OrderDetailStateView
        mode="denied"
        ordersPath={vm.stateBackPath}
        backLabel={vm.stateBackLabel}
      />
    );
  }
  if (orderQuery.data && !vm.canAccessBranch(orderQuery.data.branch_id)) {
    return (
      <OrderDetailStateView
        mode="denied-branch"
        ordersPath={vm.stateBackPath}
        backLabel={vm.stateBackLabel}
      />
    );
  }
  if (!vm.id) {
    return (
      <OrderDetailStateView
        mode="missing-id"
        ordersPath={vm.stateBackPath}
        backLabel={vm.stateBackLabel}
      />
    );
  }
  if (orderQuery.isPending) {
    return vm.showSkeleton ? (
      <OrderDetailStateView
        mode="loading"
        ordersPath={vm.stateBackPath}
        backLabel={vm.stateBackLabel}
      />
    ) : (
      <div aria-busy="true" className="min-h-[320px]" />
    );
  }
  if (orderQuery.isError || !vm.order) {
    return (
      <OrderDetailStateView
        mode="error"
        ordersPath={vm.stateBackPath}
        backLabel={vm.stateBackLabel}
        error={orderQuery.error}
        onRetry={() => void orderQuery.refetch()}
      />
    );
  }

  const order = vm.order;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        title={order.order_no}
        copyLabel="order number"
        status={<OrderStatusBadge status={order.order_status} />}
        description={`Currency: ${order.currency_code}`}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {vm.canWrite && order.order_status === 'COMPLETED' ? (
              <Link
                to={ordersPath}
                className={buttonVariants({ variant: 'primary' })}
              >
                New Sale
              </Link>
            ) : null}
            <Link
              to={vm.backToPath}
              className={buttonVariants({ variant: 'secondary' })}
            >
              <ArrowLeft className="h-4 w-4" aria-hidden="true" />
              {vm.backLabel}
            </Link>
          </div>
        }
      />

      <OrderCheckoutWorkspace
        key={[
          vm.currentUser?.user_id,
          vm.runtime,
          vm.writeBranchId,
          vm.canWrite,
          order.sales_order_id,
        ].join(':')}
        order={order}
        branchLabel={vm.branchLabel}
        runtime={vm.runtime}
        isBranchActive={vm.isOrderBranchActive}
        canWrite={
          vm.canWrite &&
          Boolean(vm.writeBranchId) &&
          order.branch_id === vm.writeBranchId &&
          vm.isOrderBranchActive
        }
        autoOpenCheckout={vm.wantsAutoCheckout}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        onRefetchOrder={() => void orderQuery.refetch()}
      />
    </div>
  );
}
