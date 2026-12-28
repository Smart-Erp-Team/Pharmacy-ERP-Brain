import { Banknote, Clock, RotateCcw, Wallet } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import type { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import { describeSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { formatCurrencyAmount } from './returnDisplay';

export interface SalesReturnsSummaryBarProps {
  summaryQuery: ReturnType<typeof useSalesInvoicesSummaryQuery>;
  invoiceFilter: boolean;
}
export function SalesReturnsSummaryBar({
  summaryQuery,
  invoiceFilter,
}: SalesReturnsSummaryBarProps) {
  const data = summaryQuery.data;
  const isLoading = !summaryQuery.isError && (summaryQuery.isPending || !data);
  const showSkeleton = useDelayedLoading(isLoading);

  const summaryError = summaryQuery.isError
    ? describeSalesReturnQueryError(summaryQuery.error, {
        fallbackTitle: 'Could not load sales returns summary',
        fallbackMessage: 'Unable to load sales returns summary.',
        resourceLabel: 'sales summary records',
      })
    : null;

  if (summaryError) {
    return (
      <Alert
        supportRef={summaryError.supportRef}
        variant="danger"
        title={summaryError.title}
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>{summaryError.message}</span>
          {summaryError.isRetryable ? (
            <Button
              variant="secondary"
              onClick={() => void summaryQuery.refetch()}
            >
              Retry
            </Button>
          ) : null}
        </div>
      </Alert>
    );
  }

  const hasPending = (data?.pending_refund_returns_count ?? 0) > 0;
  const code = data?.currency_code ?? '';

  const cards = [
    {
      label: 'Returns Count',
      value: data ? String(data.returns_count) : '',
      helper: invoiceFilter
        ? 'Invoice ID filters the table only. Totals use branch and dates.'
        : 'Posted returns matching filters',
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
                showSkeleton ? (
                  <div className="mt-2 min-h-[58px]">
                    <Skeleton className="h-7 w-24" />
                    <Skeleton className="mt-2 h-3.5 w-28" />
                  </div>
                ) : (
                  <div className="mt-2 min-h-[58px]" />
                )
              ) : (
                <div className="mt-2 min-h-[58px]">
                  <p className="text-metric text-text font-bold tracking-tight tabular-nums">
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
                </div>
              )}
            </Card>
          );
        })}
      </div>
    </UpdatingSurface>
  );
}
