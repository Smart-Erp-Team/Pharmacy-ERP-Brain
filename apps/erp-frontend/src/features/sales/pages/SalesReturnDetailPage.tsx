import { useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Link, useParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useAuth } from '../../../hooks/useAuth';
import { canReadSales } from '../../../lib/auth/permissions';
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
  const { runtime, scopes, canAccessBranch } = useAuth();
  const [settlingId, setSettlingId] = useState<string | null>(null);
  const canRead = canReadSales(scopes);
  const normalizedId = id?.trim() ?? '';
  const returnQuery = useSalesReturnQuery(normalizedId || undefined, {
    enabled: canRead && Boolean(normalizedId),
  });
  const detail = returnQuery.data;
  const showSettleRefund =
    !!detail &&
    canAccessBranch(detail.branch_id) &&
    canShowSettleRefundAction(detail.status, detail.refund_status, scopes);
  const local = runtime === 'BranchLocal';
  const settleOpen = settlingId === normalizedId && local && showSettleRefund;
  const invoiceQuery = useSalesInvoiceQuery(detail?.invoice_id, {
    enabled: settleOpen && Boolean(detail?.invoice_id),
  });
  const settleProps = {
    showSettleRefund,
    isBranchLocal: local,
    onSettleRefund: () => setSettlingId(normalizedId),
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Operations · Sales Returns"
        title={detail ? detail.return_no : 'Sales Return Detail'}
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
            className="border-border-strong bg-surface text-text hover:bg-background text-body inline-flex min-h-9 items-center gap-2 rounded-sm border px-3.5 font-semibold transition-colors"
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            Back to returns
          </Link>
        }
      />
      {!canRead ? (
        <Alert variant="warning" title="Access restricted">
          Viewing sales return details requires the sales:read permission scope.
        </Alert>
      ) : !normalizedId ? (
        <Alert variant="danger" title="Missing sales return ID">
          No sales return identifier was provided in the route.
        </Alert>
      ) : returnQuery.isPending ? (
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
      ) : returnQuery.isError || !detail ? (
        <Alert variant="danger" title="Could not load sales return">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <span>
              {formatSalesReturnQueryError(
                returnQuery.error,
                'Unable to load sales return details.'
              )}
            </span>
            <Button
              variant="secondary"
              onClick={() => void returnQuery.refetch()}
            >
              Retry
            </Button>
          </div>
        </Alert>
      ) : (
        <>
          <SalesReturnHeaderCard
            detail={detail}
            buildInvoiceDetailPath={buildInvoiceDetailPath}
            {...settleProps}
          />
          <SalesReturnLinesTable lines={detail.lines} />
          <SalesReturnStockMovementsCard movements={detail.stock_movements} />
          <SalesReturnRefundsCard
            refundStatus={detail.refund_status}
            refunds={detail.refunds}
            {...settleProps}
          />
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
