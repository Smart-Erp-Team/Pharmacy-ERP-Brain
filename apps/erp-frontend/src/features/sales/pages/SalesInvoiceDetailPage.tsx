import { useMemo } from 'react';
import { Link, useParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { useAuth } from '../../../hooks/useAuth';
import {
  canCreateSalesReturn,
  canReadSales,
} from '../../../lib/auth/permissions';
import { useAllBranchesQuery } from '../../branches';
import { SalesInvoiceDetailHeader } from '../components/invoices/SalesInvoiceDetailHeader';
import { SalesInvoiceDetailSkeleton } from '../components/invoices/SalesInvoiceDetailSkeleton';
import { SalesInvoiceErrorState } from '../components/invoices/SalesInvoiceErrorState';
import { SalesInvoiceLinesTable } from '../components/invoices/SalesInvoiceLinesTable';
import { SalesInvoicePaymentsTable } from '../components/invoices/SalesInvoicePaymentsTable';
import { SalesInvoiceRefundsCard } from '../components/invoices/SalesInvoiceRefundsCard';
import { SalesInvoiceSummaryCard } from '../components/invoices/SalesInvoiceSummaryCard';
import {
  buildBranchLabelMap,
  resolveBranchLabel,
} from '../components/invoices/invoiceFormatters';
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
  const { runtime, scopes, branchScope } = useAuth();
  const canRead = canReadSales(scopes);
  const canCreateReturn = canCreateSalesReturn(runtime, scopes);

  const invoiceQuery = useSalesInvoiceQuery(id, { enabled: canRead });
  const branchesQuery = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead && branchScope === 'ALL' }
  );

  const branchNameById = useMemo(
    () => buildBranchLabelMap(branchesQuery.data ?? []),
    [branchesQuery.data]
  );

  if (!canRead) {
    return (
      <div className="flex flex-col gap-4">
        <Alert variant="danger" title="Access denied">
          You do not have permission to view sales invoices.
        </Alert>
        <div>
          <Link
            to={invoicesPath}
            className="text-body text-primary font-semibold hover:underline"
          >
            Back to invoices
          </Link>
        </div>
      </div>
    );
  }

  if (invoiceQuery.isPending) {
    return <SalesInvoiceDetailSkeleton />;
  }

  if (invoiceQuery.isError || !invoiceQuery.data) {
    return (
      <SalesInvoiceErrorState
        error={invoiceQuery.error}
        invoicesPath={invoicesPath}
        onRetry={() => {
          void invoiceQuery.refetch();
        }}
      />
    );
  }

  const invoice = invoiceQuery.data;
  const branchLabel = resolveBranchLabel(invoice.branch_id, branchNameById);
  const orderDetailPath = buildOrderDetailPath(invoice.sales_order_id);
  const createReturnPath = canCreateReturn
    ? `${returnsPath}?invoiceId=${encodeURIComponent(invoice.invoice_id)}`
    : null;

  return (
    <div className="flex flex-col gap-6">
      <SalesInvoiceDetailHeader
        invoice={invoice}
        branchLabel={branchLabel}
        invoicesPath={invoicesPath}
        orderDetailPath={orderDetailPath}
        createReturnPath={createReturnPath}
      />

      <SalesInvoiceSummaryCard
        invoice={invoice}
        branchLabel={branchLabel}
        orderDetailPath={orderDetailPath}
      />

      <SalesInvoiceLinesTable
        lines={invoice.lines}
        currencyCode={invoice.currency_code}
      />

      <SalesInvoicePaymentsTable
        payments={invoice.payments}
        currencyCode={invoice.currency_code}
      />

      <SalesInvoiceRefundsCard
        refunds={invoice.refunds}
        currencyCode={invoice.currency_code}
        paidAmount={invoice.paid_amount}
        refundedAmount={invoice.refunded_amount}
        returnsPath={returnsPath}
      />
    </div>
  );
}
