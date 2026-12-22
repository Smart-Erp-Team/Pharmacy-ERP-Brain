import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { getServerSupportTraceId } from '../../../lib/api/errorFormatting';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { useSalesAccess } from '../hooks/useSalesBranches';
import { useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Link, useParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { getReturnStatusBadgeVariant } from '../components/returns/returnDisplay';
import { SalesReturnHeaderCard } from '../components/returns/SalesReturnHeaderCard';
import { SalesReturnLinesTable } from '../components/returns/SalesReturnLinesTable';
import { SalesReturnRefundsCard } from '../components/returns/SalesReturnRefundsCard';
import { SalesReturnStockMovementsCard } from '../components/returns/SalesReturnStockMovementsCard';
import { SettleRefundModal } from '../components/returns/SettleRefundModal';
import { useSalesInvoiceQuery } from '../hooks/useSalesInvoices';
import { useSalesReturnQuery } from '../hooks/useSalesReturns';
import { formatSalesReturnQueryError } from '../schemas/salesReturnErrorMapper';
import {
  buildSettleTargetFromDetail,
  canShowSettleRefundAction,
} from '../schemas/settleRefundSchema';

export interface SalesReturnDetailPageProps {
  returnsPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnDetailPage({
  returnsPath,
  buildInvoiceDetailPath,
}: SalesReturnDetailPageProps) {
  const { id } = useParams<{ id: string }>();
  const { runtime, scopes, canAccessBranch, canRead, writeBranchId } =
    useSalesAccess();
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

  const documentClass = detail && !returnQuery.isError ? 'sales-document' : '';
  return (
    <div className={`flex flex-col gap-6 ${documentClass}`}>
      <PageHeading
        eyebrow="Sales & POS"
        title={detail ? detail.return_no : 'Sales Return Detail'}
        copyLabel={detail ? 'return number' : undefined}
        description={
          canRead && normalizedId
            ? 'Posted return lines in base units, inventory ledger movements, and cash refund records.'
            : undefined
        }
        status={
          detail ? (
            <Badge variant={getReturnStatusBadgeVariant(detail.status)} dot>
              {detail.status}
            </Badge>
          ) : undefined
        }
        actions={
          <Link
            to={returnsPath}
            className={buttonVariants({
              variant: 'secondary',
              className: 'no-print',
            })}
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            Back to returns
          </Link>
        }
      />
      {!canRead || (returnQuery.data && !detail) ? (
        <Alert variant="warning" title="Access restricted">
          You do not have permission to view this sales return.
        </Alert>
      ) : !normalizedId ? (
        <Alert variant="danger" title="Missing sales return ID">
          No sales return identifier was provided in the route.
        </Alert>
      ) : returnQuery.isPending ? (
        showSkeleton ? (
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
          title="Could not load sales return"
          error={{
            message: formatSalesReturnQueryError(
              returnQuery.error,
              'Unable to load sales return details.'
            ),
            supportRef: getServerSupportTraceId(returnQuery.error),
          }}
          onRetry={() => void returnQuery.refetch()}
        />
      ) : (
        <>
          <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1fr)_340px] print:block">
            <div className="flex min-w-0 flex-col gap-6">
              <SalesReturnLinesTable
                lines={detail.lines}
                currencyCode={invoiceQuery.data?.currency_code}
              />
              <SalesReturnStockMovementsCard
                movements={detail.stock_movements}
              />
              <SalesReturnRefundsCard
                refundStatus={detail.refund_status}
                refunds={detail.refunds}
                currencyCode={invoiceQuery.data?.currency_code}
              />
            </div>
            <aside className="xl:sticky xl:top-[84px] print:static print:mt-4">
              <SalesReturnHeaderCard
                detail={detail}
                currencyCode={invoiceQuery.data?.currency_code}
                buildInvoiceDetailPath={buildInvoiceDetailPath}
                {...settleProps}
              />
            </aside>
          </div>
          {settleOpen && (
            <SettleRefundModal
              open
              target={buildSettleTargetFromDetail(
                detail,
                invoiceQuery.data?.currency_code
              )}
              onClose={() => setSettlingId(null)}
            />
          )}
        </>
      )}
    </div>
  );
}
