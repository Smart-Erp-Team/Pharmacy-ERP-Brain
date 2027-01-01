import { useMemo, useState } from 'react';
import { useLocation, useParams } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { readDetailReturnContext } from '../../../lib/navigationState';
import {
  buildBranchLabelsMap,
  formatReturnBranch,
} from '../components/returns/returnDisplay';
import { buildReturnThermalReceiptProps } from '../components/thermalReceiptBuilders';
import { describeSalesReturnQueryError } from '../schemas/salesReturnErrorMapper';
import { canShowSettleRefundAction } from '../schemas/settleRefundSchema';
import { useHistoryBranchLabels, useSalesBranches } from './useSalesBranches';
import { useSalesInvoiceQuery } from './useSalesInvoices';
import { useSalesReturnQuery } from './useSalesReturns';

export function useSalesReturnDetail(returnsPath: string) {
  const { id } = useParams<{ id: string }>();
  const location = useLocation();
  const returnContext = readDetailReturnContext(location.state);
  const { organizationCode } = useAuth();
  const {
    branches,
    directoryReady,
    access: { runtime, scopes, canAccessBranch, canRead, writeBranchId },
  } = useSalesBranches();
  const [settlingId, setSettlingId] = useState<string | null>(null);
  const normalizedId = id?.trim() ?? '';
  const returnQuery = useSalesReturnQuery(normalizedId, { enabled: canRead });
  const showSkeleton = useDelayedLoading(returnQuery.isPending);
  const data = returnQuery.data;
  const detail =
    canRead && data && canAccessBranch(data.branch_id) ? data : undefined;
  const invoiceQuery = useSalesInvoiceQuery(detail?.invoice_id, {
    enabled: Boolean(detail?.invoice_id),
  });
  const local = runtime === 'BranchLocal';
  const isSameWriteBranch =
    !local || (Boolean(writeBranchId) && detail?.branch_id === writeBranchId);
  const hasRemainingRefundableBalance =
    !invoiceQuery.data ||
    Math.round(
      (invoiceQuery.data.paid_amount - invoiceQuery.data.refunded_amount) * 100
    ) /
      100 >
      0;
  const showSettleRefund =
    local &&
    !!detail &&
    canShowSettleRefundAction(detail.status, detail.refund_status, scopes);
  const canSettleHere =
    local && isSameWriteBranch && hasRemainingRefundableBalance;
  const settleOpen =
    settlingId === normalizedId && canSettleHere && showSettleRefund;
  const settleProps = {
    showSettleRefund,
    isBranchLocal: canSettleHere,
    onSettleRefund: () => {
      if (!canSettleHere) return;
      setSettlingId(normalizedId);
    },
  };

  const activeLabels = useMemo(
    () => buildBranchLabelsMap(branches),
    [branches]
  );
  const branchLabels = useHistoryBranchLabels(
    activeLabels,
    directoryReady,
    detail ? [detail] : undefined
  );
  const currency = invoiceQuery.data?.currency_code ?? 'EGP';
  const receiptProps =
    detail && !returnQuery.isError
      ? buildReturnThermalReceiptProps(
          detail,
          currency,
          organizationCode,
          formatReturnBranch(
            branchLabels.get(detail.branch_id),
            detail.branch_id
          )
        )
      : null;
  const returnError =
    returnQuery.isError || !detail
      ? describeSalesReturnQueryError(returnQuery.error, {
          fallbackTitle: 'Could not load sales return',
          fallbackMessage: 'Unable to load sales return details.',
          resourceLabel: 'sales return records',
          notFoundTitle: 'Sales return not found',
        })
      : null;

  return {
    canRead,
    normalizedId,
    returnQuery,
    showSkeleton,
    detail,
    invoiceCurrencyCode: invoiceQuery.data?.currency_code,
    settleOpen,
    settleProps,
    closeSettle: () => setSettlingId(null),
    receiptProps,
    returnError,
    backToPath: returnContext?.returnTo ?? returnsPath,
    backLabel: returnContext?.returnLabel ?? 'Back to returns',
    currentReturnPath: normalizedId
      ? `${returnsPath}/${encodeURIComponent(normalizedId)}`
      : undefined,
  };
}
