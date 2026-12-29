import { ArrowLeft } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Skeleton } from '../../../components/ui/Skeleton';
import { humanizeEnumCode } from '../../../lib/formatters/enumLabels';
import { SalesPrintButton } from '../components/SalesPrintButton';
import { ThermalReceiptLayout } from '../components/ThermalReceiptLayout';
import { getReturnStatusBadgeVariant } from '../components/returns/returnDisplay';
import { SalesReturnHeaderCard } from '../components/returns/SalesReturnHeaderCard';
import { SalesReturnLinesTable } from '../components/returns/SalesReturnLinesTable';
import { SalesReturnRefundsCard } from '../components/returns/SalesReturnRefundsCard';
import { SalesReturnStockMovementsCard } from '../components/returns/SalesReturnStockMovementsCard';
import { SettleRefundModal } from '../components/returns/SettleRefundModal';
import { useSalesReturnDetail } from '../hooks/useSalesReturnDetail';
import { buildSettleTargetFromDetail } from '../schemas/settleRefundSchema';

export interface SalesReturnDetailPageProps {
  returnsPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnDetailPage({
  returnsPath,
  buildInvoiceDetailPath,
}: SalesReturnDetailPageProps) {
  const vm = useSalesReturnDetail(returnsPath);
  const { detail, returnQuery, returnError } = vm;
  const documentClass = detail && !returnQuery.isError ? 'sales-document' : '';

  return (
    <div className={`flex flex-col gap-6 ${documentClass}`}>
      <div className="flex flex-col gap-6 print:hidden">
        <PageHeading
          eyebrow="Sales"
          title={detail ? detail.return_no : 'Sales Return Detail'}
          copyLabel={detail ? 'return number' : undefined}
          description={
            vm.canRead && vm.normalizedId
              ? 'Posted return lines in base units, inventory ledger movements, and cash refund records.'
              : undefined
          }
          status={
            detail ? (
              <Badge variant={getReturnStatusBadgeVariant(detail.status)} dot>
                {humanizeEnumCode(detail.status)}
              </Badge>
            ) : undefined
          }
          actions={
            <div className="no-print flex flex-wrap items-center gap-2">
              {detail ? <SalesPrintButton documentName="Return" /> : null}
              <Link
                to={vm.backToPath}
                className={buttonVariants({
                  variant: 'secondary',
                  className: 'no-print',
                })}
              >
                <ArrowLeft className="h-4 w-4" aria-hidden="true" />
                {vm.backLabel}
              </Link>
            </div>
          }
        />
        {!vm.canRead || (returnQuery.data && !detail) ? (
          <Alert variant="warning" title="Access restricted">
            You do not have permission to view this sales return.
          </Alert>
        ) : !vm.normalizedId ? (
          <Alert variant="danger" title="Missing sales return ID">
            No sales return identifier was provided in the route.
          </Alert>
        ) : returnQuery.isPending ? (
          vm.showSkeleton ? (
            <div
              role="status"
              aria-busy="true"
              aria-label="Loading sales return detail"
              className="flex flex-col gap-4"
            >
              <Skeleton className="h-32 w-full" />
              <Skeleton className="h-40 w-full" />
              <Skeleton className="h-32 w-full" />
            </div>
          ) : (
            <div aria-busy="true" className="min-h-[320px]" />
          )
        ) : returnQuery.isError || !detail ? (
          <ErrorAlert
            title={returnError?.title ?? 'Could not load sales return'}
            error={returnError}
            onRetry={
              returnError?.isRetryable
                ? () => void returnQuery.refetch()
                : undefined
            }
          />
        ) : (
          <>
            <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
              <div className="flex min-w-0 flex-col gap-6">
                <SalesReturnLinesTable
                  lines={detail.lines}
                  currencyCode={vm.invoiceCurrencyCode}
                />
                <SalesReturnRefundsCard
                  refundStatus={detail.refund_status}
                  refunds={detail.refunds}
                  currencyCode={vm.invoiceCurrencyCode}
                />
                <details className="border-border bg-surface rounded-lg border">
                  <summary className="text-body text-text-secondary focus-visible:ring-primary/40 cursor-pointer rounded-md px-4 py-3 font-semibold focus-visible:ring-2 focus-visible:outline-none">
                    Stock movement details
                  </summary>
                  <div className="border-border border-t p-2">
                    <SalesReturnStockMovementsCard
                      movements={detail.stock_movements}
                    />
                  </div>
                </details>
              </div>
              <aside className="xl:sticky xl:top-[84px]">
                <SalesReturnHeaderCard
                  detail={detail}
                  currencyCode={vm.invoiceCurrencyCode}
                  currentReturnPath={vm.currentReturnPath}
                  buildInvoiceDetailPath={buildInvoiceDetailPath}
                  {...vm.settleProps}
                />
              </aside>
            </div>
            {vm.settleOpen && (
              <SettleRefundModal
                open
                target={buildSettleTargetFromDetail(
                  detail,
                  vm.invoiceCurrencyCode
                )}
                onClose={vm.closeSettle}
              />
            )}
          </>
        )}
      </div>
      {vm.receiptProps ? <ThermalReceiptLayout {...vm.receiptProps} /> : null}
    </div>
  );
}
