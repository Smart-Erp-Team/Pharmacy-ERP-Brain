import { useEffect, useMemo } from 'react';
import { useLocation, useParams, useSearchParams } from 'react-router-dom';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { canWriteSalesOrders } from '../../../lib/auth/permissions';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { readDetailReturnContext } from '../../../lib/navigationState';
import { buildBranchLookup } from '../schemas/salesOrderSchema';
import { useHistoryBranchLabels, useSalesBranches } from './useSalesBranches';
import { useSalesOrderQuery } from './useSalesOrders';

export function useSalesOrderDetail(ordersPath: string, invoicesPath?: string) {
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
    if (!wantsAutoCheckout || !loadedOrderId) return;
    const nextParams = new URLSearchParams(searchParams);
    nextParams.delete('checkout');
    setSearchParams(nextParams, { replace: true });
  }, [loadedOrderId, searchParams, setSearchParams, wantsAutoCheckout]);

  const isCloud = runtime === 'Cloud';
  const fallbackBackPath = isCloud ? (invoicesPath ?? ordersPath) : ordersPath;
  const fallbackBackLabel = isCloud ? 'Back to Sales & Returns' : 'Back to POS';
  const stateBackPath = returnContext?.returnTo ?? fallbackBackPath;
  const stateBackLabel = returnContext?.returnLabel ?? fallbackBackLabel;

  const order = orderQuery.data;
  const isOrderBranchActive =
    !order ||
    !directoryReady ||
    branchLookup.active.some((branch) => branch.branch_id === order.branch_id);
  const branchLabel = order
    ? (branchNameById.get(order.branch_id) ??
      formatFallbackEntityLabel('branch', order.branch_id).label)
    : '';
  const isHeldOrCancelled =
    order?.order_status === 'DRAFT' || order?.order_status === 'CANCELLED';
  const defaultBackPath = isCloud
    ? isHeldOrCancelled
      ? `${invoicesPath ?? ordersPath}?tab=held`
      : (invoicesPath ?? ordersPath)
    : ordersPath;

  return {
    id,
    currentUser,
    runtime,
    canRead,
    canWrite,
    canAccessBranch,
    writeBranchId,
    wantsAutoCheckout,
    orderQuery,
    showSkeleton,
    order,
    isOrderBranchActive,
    branchLabel,
    stateBackPath,
    stateBackLabel,
    backToPath: returnContext?.returnTo ?? defaultBackPath,
    backLabel: returnContext?.returnLabel ?? fallbackBackLabel,
  };
}
