import { useMemo } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Link, useLocation, useParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { canCreateSalesReturn } from '../../../lib/auth/permissions';
import { readDetailReturnContext } from '../../../lib/navigationState';
import {
  buildBranchLabelMap,
  resolveBranchLabel,
} from '../components/invoices/invoiceFormatters';
import { SalesInvoiceDetailHeader } from '../components/invoices/SalesInvoiceDetailHeader';
import { SalesInvoiceDetailSkeleton } from '../components/invoices/SalesInvoiceDetailSkeleton';
import { SalesInvoiceErrorState } from '../components/invoices/SalesInvoiceErrorState';
import { SalesInvoiceLinesTable } from '../components/invoices/SalesInvoiceLinesTable';
import { SalesInvoicePaymentsTable } from '../components/invoices/SalesInvoicePaymentsTable';
import { SalesInvoiceRefundsCard } from '../components/invoices/SalesInvoiceRefundsCard';
import { SalesInvoiceSummaryCard } from '../components/invoices/SalesInvoiceSummaryCard';
import { ThermalReceiptLayout } from '../components/ThermalReceiptLayout';
import { buildInvoiceThermalReceiptProps } from '../components/thermalReceiptBuilders';
import {
  useHistoryBranchLabels,
  useSalesBranches,
} from '../hooks/useSalesBranches';
import { useSalesInvoiceQuery } from '../hooks/useSalesInvoices';

export interface SalesInvoiceDetailPageProps {
  invoicesPath: string;
  returnsPath: string;
  buildOrderDetailPath: (id: string) => string;
}

export function SalesInvoiceDetailPage({
  invoicesPath,
  returnsPath,
  buildOrderDetailPath,
}: SalesInvoiceDetailPageProps) {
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

  if (
    !canRead ||
    (invoiceQuery.data && !canAccessBranch(invoiceQuery.data.branch_id))
  ) {
    return (
      <div className="flex flex-col gap-4">
        <Alert variant="danger" title="Access denied">
          You do not have permission to view this invoice.
        </Alert>
        <div>
          <Link
            to={invoicesPath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            Back to invoices
          </Link>
        </div>
      </div>
    );
  }
  if (invoiceQuery.isPending) {
    return showSkeleton ? (
      <SalesInvoiceDetailSkeleton />
    ) : (
      <div aria-busy="true" className="min-h-[320px]" />
    );
  }
  if (invoiceQuery.isError || !invoiceQuery.data) {
    return (
      <SalesInvoiceErrorState
        error={invoiceQuery.error}
        invoicesPath={invoicesPath}
        onRetry={() => void invoiceQuery.refetch()}
      />
    );
  }

  const invoice = invoiceQuery.data;
  const branchLabel = resolveBranchLabel(invoice.branch_id, branchNameById);
  const currentInvoicePath = `${invoicesPath}/${encodeURIComponent(invoice.invoice_id)}`;
  const orderDetailPath = buildOrderDetailPath(invoice.sales_order_id);
  const isFullyRefunded = invoice.payment_status === 'REFUNDED';
  const createReturnPath =
    canCreateReturn &&
    !isFullyRefunded &&
    Boolean(writeBranchId) &&
    invoice.branch_id === writeBranchId
      ? `${returnsPath}?invoiceId=${encodeURIComponent(invoice.invoice_id)}`
      : null;
  const receiptProps = buildInvoiceThermalReceiptProps(
    invoice,
    organizationCode,
    branchLabel
  );

  return (
    <div className="sales-document flex flex-col gap-6">
      <div className="flex flex-col gap-6 print:hidden">
        <SalesInvoiceDetailHeader
          invoice={invoice}
          branchLabel={branchLabel}
          invoicesPath={returnContext?.returnTo ?? invoicesPath}
          backLabel={returnContext?.returnLabel}
          currentInvoicePath={currentInvoicePath}
          orderDetailPath={orderDetailPath}
          createReturnPath={createReturnPath}
        />
        <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
          <div className="flex min-w-0 flex-col gap-6">
            <SalesInvoiceLinesTable
              lines={invoice.lines}
              currencyCode={invoice.currency_code}
            />
            <SalesInvoicePaymentsTable
              payments={invoice.payments}
              currencyCode={invoice.currency_code}
            />
            <SalesInvoiceRefundsCard
              invoiceId={invoice.invoice_id}
              currentInvoicePath={currentInvoicePath}
              refunds={invoice.refunds}
              currencyCode={invoice.currency_code}
              paidAmount={invoice.paid_amount}
              refundedAmount={invoice.refunded_amount}
              returnsPath={returnsPath}
            />
          </div>
          <aside className="xl:sticky xl:top-[84px]">
            <SalesInvoiceSummaryCard
              invoice={invoice}
              branchLabel={branchLabel}
            />
          </aside>
        </div>
      </div>
      <ThermalReceiptLayout {...receiptProps} />
    </div>
  );
}
