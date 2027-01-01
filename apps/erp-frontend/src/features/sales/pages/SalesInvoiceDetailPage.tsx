import { ArrowLeft } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { SalesInvoiceDetailHeader } from '../components/invoices/SalesInvoiceDetailHeader';
import { SalesInvoiceDetailSkeleton } from '../components/invoices/SalesInvoiceDetailSkeleton';
import { SalesInvoiceErrorState } from '../components/invoices/SalesInvoiceErrorState';
import { SalesInvoiceLinesTable } from '../components/invoices/SalesInvoiceLinesTable';
import { SalesInvoicePaymentsTable } from '../components/invoices/SalesInvoicePaymentsTable';
import { SalesInvoiceRefundsCard } from '../components/invoices/SalesInvoiceRefundsCard';
import { SalesInvoiceSummaryCard } from '../components/invoices/SalesInvoiceSummaryCard';
import { ThermalReceiptLayout } from '../components/ThermalReceiptLayout';
import { useSalesInvoiceDetail } from '../hooks/useSalesInvoiceDetail';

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
  const vm = useSalesInvoiceDetail(
    invoicesPath,
    returnsPath,
    buildOrderDetailPath
  );

  if (vm.denied) {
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
  if (vm.invoiceQuery.isPending) {
    return vm.showSkeleton ? (
      <SalesInvoiceDetailSkeleton />
    ) : (
      <div aria-busy="true" className="min-h-[320px]" />
    );
  }
  if (vm.invoiceQuery.isError || !vm.invoice) {
    return (
      <SalesInvoiceErrorState
        error={vm.invoiceQuery.error}
        invoicesPath={invoicesPath}
        onRetry={() => void vm.invoiceQuery.refetch()}
      />
    );
  }

  const { invoice } = vm;

  return (
    <div className="sales-document flex flex-col gap-6">
      <div className="flex flex-col gap-6 print:hidden">
        <SalesInvoiceDetailHeader
          invoice={invoice}
          branchLabel={vm.branchLabel}
          invoicesPath={vm.backPath}
          backLabel={vm.backLabel}
          currentInvoicePath={vm.currentInvoicePath}
          orderDetailPath={vm.orderDetailPath}
          createReturnPath={vm.createReturnPath}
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
              currentInvoicePath={vm.currentInvoicePath}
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
              branchLabel={vm.branchLabel}
            />
          </aside>
        </div>
      </div>
      <ThermalReceiptLayout {...vm.receiptProps} />
    </div>
  );
}
