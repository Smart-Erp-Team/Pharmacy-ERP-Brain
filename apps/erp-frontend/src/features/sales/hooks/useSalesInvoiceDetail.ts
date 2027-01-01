import { useMemo } from 'react';
import { useLocation, useParams } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { canCreateSalesReturn } from '../../../lib/auth/permissions';
import { readDetailReturnContext } from '../../../lib/navigationState';
import {
  buildBranchLabelMap,
  resolveBranchLabel,
} from '../components/invoices/invoiceFormatters';
import { buildInvoiceThermalReceiptProps } from '../components/thermalReceiptBuilders';
import { useHistoryBranchLabels, useSalesBranches } from './useSalesBranches';
import { useSalesInvoiceQuery } from './useSalesInvoices';

export function useSalesInvoiceDetail(
  invoicesPath: string,
  returnsPath: string,
  buildOrderDetailPath: (id: string) => string
) {
  const { id } = useParams<{ id: string }>();
  const location = useLocation();
  const returnContext = readDetailReturnContext(location.state);
  const { organizationCode } = useAuth();
  const {
    branches,
    directoryReady,
    access: { runtime, scopes, canAccessBranch, writeBranchId, canRead },
  } = useSalesBranches();
  const canCreateReturn = canCreateSalesReturn(runtime, scopes);
  const invoiceQuery = useSalesInvoiceQuery(id, { enabled: canRead });
  const showSkeleton = useDelayedLoading(invoiceQuery.isPending);
  const activeLabels = useMemo(() => buildBranchLabelMap(branches), [branches]);
  const branchNameById = useHistoryBranchLabels(
    activeLabels,
    directoryReady,
    invoiceQuery.data ? [invoiceQuery.data] : undefined
  );

  const denied =
    !canRead ||
    Boolean(invoiceQuery.data && !canAccessBranch(invoiceQuery.data.branch_id));
  const invoice = invoiceQuery.data;

  if (!invoice) {
    return { denied, invoiceQuery, showSkeleton, invoice: null };
  }

  const branchLabel = resolveBranchLabel(invoice.branch_id, branchNameById);
  const currentInvoicePath = `${invoicesPath}/${encodeURIComponent(invoice.invoice_id)}`;
  const createReturnPath =
    canCreateReturn &&
    invoice.payment_status !== 'REFUNDED' &&
    Boolean(writeBranchId) &&
    invoice.branch_id === writeBranchId
      ? `${returnsPath}?invoiceId=${encodeURIComponent(invoice.invoice_id)}`
      : null;

  return {
    denied,
    invoiceQuery,
    showSkeleton,
    invoice,
    branchLabel,
    backPath: returnContext?.returnTo ?? invoicesPath,
    backLabel: returnContext?.returnLabel,
    currentInvoicePath,
    orderDetailPath: buildOrderDetailPath(invoice.sales_order_id),
    createReturnPath,
    receiptProps: buildInvoiceThermalReceiptProps(
      invoice,
      organizationCode,
      branchLabel
    ),
  };
}
