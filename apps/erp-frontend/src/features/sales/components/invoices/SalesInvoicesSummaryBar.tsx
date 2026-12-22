import {
  Banknote,
  Clock,
  FileText,
  RotateCcw,
  TrendingUp,
  Wallet,
} from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import type { SalesInvoicesSummaryQueryParams } from '../../../../types/api';
import { useSalesInvoicesSummaryQuery } from '../../hooks/useSalesInvoices';
import { formatCurrencyAmount, formatInvoicesError } from './invoiceFormatters';

export interface SalesInvoicesSummaryBarProps {
  params: SalesInvoicesSummaryQueryParams;
  enabled?: boolean;
}

const KPI_ICONS = [
  TrendingUp,
  Wallet,
  Banknote,
  RotateCcw,
  FileText,
  Clock,
] as const;

export function SalesInvoicesSummaryBar({
  params,
  enabled = true,
}: SalesInvoicesSummaryBarProps) {
  const query = useSalesInvoicesSummaryQuery(params, { enabled });
  const data = query.data;
  const isLoading = !query.isError && (query.isPending || !data);
  const showSkeleton = useDelayedLoading(isLoading);

  if (query.isError) {
    return (
      <Alert variant="danger" title="Could not load sales financial summary">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>
            {formatInvoicesError(true, query.error) ??
              'Unable to load sales financial summary.'}
          </span>
          <Button variant="secondary" onClick={() => void query.refetch()}>
            Retry
          </Button>
        </div>
      </Alert>
    );
  }

  const code = data?.currency_code ?? '';
  const pending = data?.pending_refund_returns_count ?? 0;
  const returns = data?.returns_count ?? 0;
  const money = (v: number | undefined) =>
    v !== undefined ? formatCurrencyAmount(v, code) : '';

  const cards = [
    ['Gross Sales', money(data?.gross_sales), 'Total invoiced grand total'],
    ['Net Sales', money(data?.net_sales), 'Gross sales minus cash refunds'],
    ['Total Paid', money(data?.total_paid), 'Collected cash payments'],
    ['Total Refunded', money(data?.total_refunded), 'Disbursed cash refunds'],
    [
      'Invoice Count',
      data ? String(data.invoice_count) : '',
      `${returns} posted return${returns === 1 ? '' : 's'}`,
    ],
    [
      'Pending Refunds',
      money(data?.pending_refund_amount),
      `${pending} unsettled return${pending === 1 ? '' : 's'}`,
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
        className="grid grid-cols-2 gap-4 lg:grid-cols-3"
      >
        {cards.map(([label, value, helper], idx) => {
          const Icon = KPI_ICONS[idx];
          const warn = idx === 5 && pending > 0;
          const tone = warn
            ? 'bg-warning-soft text-warning'
            : 'bg-background text-text-muted';
          return (
            <Card key={label} className="p-4">
              <div className="flex items-start justify-between gap-2">
                <p className="text-body-sm text-text-secondary font-semibold">
                  {label}
                </p>
                <span
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-md ${tone}`}
                >
                  <Icon className="h-3.5 w-3.5" aria-hidden="true" />
                </span>
              </div>
              {isLoading ? (
                showSkeleton ? (
                  <>
                    <Skeleton className="mt-2 h-7 w-24" />
                    <Skeleton className="mt-2 h-3.5 w-28" />
                  </>
                ) : (
                  <div className="mt-2 min-h-[50px]" />
                )
              ) : (
                <>
                  <p className="text-metric text-text mt-2 font-bold tracking-tight tabular-nums">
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
            </Card>
          );
        })}
      </div>
    </UpdatingSurface>
  );
}
