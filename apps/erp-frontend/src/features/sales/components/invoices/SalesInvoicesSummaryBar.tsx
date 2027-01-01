import { Banknote, RotateCcw, TrendingUp, Wallet } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { formatNumericDisplay } from '../../../../lib/formatCurrencyAmount';
import type { SalesInvoicesSummaryQueryParams } from '../../../../types/api';
import { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import {
  describeInvoicesQueryError,
  formatCurrencyAmount,
} from './invoiceFormatters';

export interface SalesInvoicesSummaryBarProps {
  params: SalesInvoicesSummaryQueryParams;
  enabled?: boolean;
}

const KPI_ICONS = [TrendingUp, Wallet, Banknote, RotateCcw] as const;

export function SalesInvoicesSummaryBar({
  params,
  enabled = true,
}: SalesInvoicesSummaryBarProps) {
  const query = useSalesInvoicesSummaryQuery(params, { enabled });
  const data = query.data;
  const isLoading = !query.isError && (query.isPending || !data);
  const showSkeleton = useDelayedLoading(isLoading);

  const summaryError = describeInvoicesQueryError(
    query.isError,
    query.error,
    'Could not load sales financial summary',
    'Unable to load sales financial summary.'
  );

  if (summaryError) {
    return (
      <Alert
        variant="danger"
        title={summaryError.title}
        supportRef={summaryError.supportRef}
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>{summaryError.message}</span>
          {summaryError.isRetryable ? (
            <Button variant="secondary" onClick={() => void query.refetch()}>
              Retry
            </Button>
          ) : null}
        </div>
      </Alert>
    );
  }

  const code = data?.currency_code ?? '';
  const invoiceCount = data?.invoice_count ?? 0;
  const pending = data?.pending_refund_returns_count ?? 0;
  const returns = data?.returns_count ?? 0;
  const money = (v: number | undefined) =>
    v !== undefined ? formatCurrencyAmount(v, code) : '';
  const count = (v: number) =>
    formatNumericDisplay(v, { minDecimals: 0, maxDecimals: 0 });

  const cards = [
    [
      'Total Sales',
      money(data?.gross_sales),
      `${count(invoiceCount)} completed sale${invoiceCount === 1 ? '' : 's'}`,
    ],
    ['Net Sales', money(data?.net_sales), 'Total sales after refunds'],
    [
      'Refunded',
      money(data?.total_refunded),
      `${count(returns)} return${returns === 1 ? '' : 's'}`,
    ],
    [
      'Pending Refunds',
      money(data?.pending_refund_amount),
      `${count(pending)} awaiting cash refund`,
    ],
  ] as const;

  return (
    <UpdatingSurface
      isUpdating={!isLoading && (query.isPlaceholderData || query.isFetching)}
    >
      <div
        role={isLoading ? 'status' : undefined}
        aria-busy={isLoading || undefined}
        aria-label={
          isLoading
            ? 'Loading sales financial summary'
            : 'Sales financial summary'
        }
        className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4"
      >
        {cards.map(([label, value, helper], idx) => {
          const Icon = KPI_ICONS[idx];
          const warn = idx === 3 && pending > 0;
          const tone = warn
            ? 'bg-warning-soft text-warning'
            : 'bg-background text-text-muted';
          return (
            <Card key={label} className="p-4 transition-colors duration-150">
              <div className="flex items-start justify-between gap-2">
                <p className="text-body-sm text-text-secondary font-medium">
                  {label}
                </p>
                <span
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-md ${tone}`}
                >
                  <Icon className="h-3.5 w-3.5" aria-hidden="true" />
                </span>
              </div>
              <div className="mt-2 min-h-[58px]">
                {isLoading ? (
                  showSkeleton ? (
                    <>
                      <Skeleton className="h-7 w-24" />
                      <Skeleton className="mt-2 h-3.5 w-28" />
                    </>
                  ) : null
                ) : (
                  <>
                    <p className="text-metric text-text font-bold tracking-tight tabular-nums">
                      {value}
                    </p>
                    <div className="mt-1">
                      {warn ? (
                        <Badge variant="warning">{helper}</Badge>
                      ) : (
                        <p className="text-caption text-text-muted">{helper}</p>
                      )}
                    </div>
                  </>
                )}
              </div>
            </Card>
          );
        })}
      </div>
    </UpdatingSurface>
  );
}
