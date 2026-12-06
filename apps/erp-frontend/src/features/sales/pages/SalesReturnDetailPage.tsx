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
import { useSalesReturnQuery } from '../hooks/useSalesReturns';
import { formatSalesReturnQueryError } from '../schemas/salesReturnErrorMapper';

export interface SalesReturnDetailPageProps {
  returnsPath: string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnDetailPage({
  returnsPath,
  buildInvoiceDetailPath,
}: SalesReturnDetailPageProps) {
  const { id } = useParams<{ id: string }>();
  const { scopes } = useAuth();
  const canRead = canReadSales(scopes);
  const normalizedId = id?.trim() ?? '';

  const returnQuery = useSalesReturnQuery(normalizedId || undefined, {
    enabled: canRead && Boolean(normalizedId),
  });

  const backLink = (
    <Link
      to={returnsPath}
      className="border-border-strong bg-surface text-text hover:bg-background text-body inline-flex min-h-9 items-center gap-2 rounded-sm border px-3.5 font-semibold transition-colors"
    >
      <ArrowLeft className="h-4 w-4" aria-hidden="true" />
      Back to returns
    </Link>
  );

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Operations · Sales Returns"
          title="Sales Return Detail"
          actions={backLink}
        />
        <Alert variant="warning" title="Access restricted">
          Viewing sales return details requires the sales:read permission scope.
        </Alert>
      </div>
    );
  }

  if (!normalizedId) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Operations · Sales Returns"
          title="Sales Return Detail"
          actions={backLink}
        />
        <Alert variant="danger" title="Missing sales return ID">
          No sales return identifier was provided in the route.
        </Alert>
      </div>
    );
  }

  const detail = returnQuery.data;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Operations · Sales Returns"
        title={detail ? detail.return_no : 'Sales Return Detail'}
        description="Posted return lines in base units, inventory ledger movements, and cash refund records."
        status={
          detail ? (
            <Badge variant={getReturnStatusBadgeVariant(detail.status)} dot>
              {detail.status}
            </Badge>
          ) : undefined
        }
        actions={backLink}
      />

      {returnQuery.isPending ? (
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
              onClick={() => {
                void returnQuery.refetch();
              }}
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
          />
          <SalesReturnLinesTable lines={detail.lines} />
          <SalesReturnStockMovementsCard movements={detail.stock_movements} />
          <SalesReturnRefundsCard
            refundStatus={detail.refund_status}
            refunds={detail.refunds}
          />
        </>
      )}
    </div>
  );
}
