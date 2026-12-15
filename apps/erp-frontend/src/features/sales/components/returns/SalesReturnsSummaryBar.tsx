import { getServerSupportTraceId } from '../../../../lib/api/errorFormatting';
import { Banknote, Clock, RotateCcw, Wallet } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import type { SalesInvoicesSummaryQueryParams } from '../../../../types/api';
import { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { formatCurrencyAmount } from './returnDisplay';

export interface SalesReturnsSummaryBarProps {
  params: Pick<
    SalesInvoicesSummaryQueryParams,
    'branch_id' | 'from_date' | 'to_date'
  >;
  enabled?: boolean;
}

export function SalesReturnsSummaryBar({
  params,
  enabled = true,
}: SalesReturnsSummaryBarProps) {
  const summaryQuery = useSalesInvoicesSummaryQuery(params, { enabled });

  if (summaryQuery.isError) {
    return (
      <Alert
        supportRef={getServerSupportTraceId(summaryQuery.error)}
        variant="danger"
        title="Could not load sales returns summary"
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>
            {formatSalesReturnQueryError(
              summaryQuery.error,
              'Unable to load sales returns summary.'
            )}
          </span>
          <Button
            variant="secondary"
            onClick={() => void summaryQuery.refetch()}
          >
            Retry
          </Button>
        </div>
      </Alert>
    );
  }

  const data = summaryQuery.data;
  const isLoading = summaryQuery.isPending || !data;
  const hasPending = (data?.pending_refund_returns_count ?? 0) > 0;
  const code = data?.currency_code ?? '';

  const cards = [
    {
      label: 'Returns Count',
      value: data ? String(data.returns_count) : '',
      helper: 'Posted returns matching filters',
      icon: RotateCcw,
      warning: false,
    },
    {
      label: 'Total Refunded',
      value: data ? formatCurrencyAmount(data.total_refunded, code) : '',
      helper: 'Disbursed cash refunds',
      icon: Banknote,
      warning: false,
    },
    {
      label: 'Pending Refund Returns',
      value: data ? String(data.pending_refund_returns_count) : '',
      helper: hasPending ? 'Awaiting cash settlement' : 'All returns settled',
      icon: Clock,
      warning: hasPending,
    },
    {
      label: 'Pending Refund Amount',
      value: data ? formatCurrencyAmount(data.pending_refund_amount, code) : '',
      helper: code ? `Unsettled balance (${code})` : 'Unsettled balance',
      icon: Wallet,
      warning: hasPending,
    },
  ];

  return (
    <UpdatingSurface
      isUpdating={
        !isLoading &&
        (summaryQuery.isPlaceholderData || summaryQuery.isFetching)
      }
    >
      <div
        role={isLoading ? 'status' : undefined}
        aria-busy={isLoading || undefined}
        aria-label={
          isLoading ? 'Loading sales returns summary' : 'Sales returns summary'
        }
        className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4"
      >
        {cards.map((item) => {
          const Icon = item.icon;
          const iconTone = item.warning
            ? 'bg-warning-soft text-warning'
            : 'bg-background text-text-muted';
          return (
            <Card key={item.label} className="p-4">
              <div className="flex items-start justify-between gap-2">
                <p className="text-body-sm text-text-secondary font-semibold">
                  {item.label}
                </p>
                <span
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-md ${iconTone}`}
                >
                  <Icon className="h-3.5 w-3.5" aria-hidden="true" />
                </span>
              </div>
              {isLoading ? (
                <>
                  <Skeleton className="mt-2 h-7 w-24" />
                  <Skeleton className="mt-2 h-3.5 w-28" />
                </>
              ) : (
                <>
                  <p className="text-title text-text mt-2 font-semibold tabular-nums">
                    {item.value}
                  </p>
                  <div className="mt-1">
                    {item.warning ? (
                      <Badge variant="warning">{item.helper}</Badge>
                    ) : (
                      <p className="text-caption text-text-muted">
                        {item.helper}
                      </p>
                    )}
                  </div>
                </>
              )}
            </Card>
          );
        })}
      </div>
    </UpdatingSurface>
  );
}
