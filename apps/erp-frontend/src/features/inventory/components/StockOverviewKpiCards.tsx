import { AlertTriangle, Boxes, Package } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Skeleton } from '../../../components/ui/Skeleton';
import type {
  InventoryStockStatusFilter,
  NormalizedDashboardOverview,
  StockBalance,
} from '../../../types/api';
import {
  StockOverviewBalancesStrip,
  StockOverviewHeaderStrip,
} from './StockOverviewMetaStrips';

export interface StockOverviewKpiCardsProps {
  overview?: NormalizedDashboardOverview;
  legacy: boolean;
  loading: boolean;
  partial: boolean;
  activeLocations?: number;
  balances?: readonly StockBalance[];
  flaggedCount?: number;
  onViewStatus: (status: InventoryStockStatusFilter) => void;
}

const ICON_WELL_CLASSES = {
  warning: 'bg-warning-soft text-warning',
  danger: 'bg-danger-soft text-danger',
} as const;

export function StockOverviewKpiCards({
  overview,
  legacy,
  loading,
  partial,
  activeLocations,
  balances,
  flaggedCount,
  onViewStatus,
}: StockOverviewKpiCardsProps) {
  const cards = [
    {
      label: 'Low stock',
      count: overview?.low_stock_count,
      helper: 'Positive balance rows at or below the reorder point',
      status: 'LOW_STOCK',
      tone: 'warning',
      icon: Boxes,
    },
    {
      label: 'Out of stock',
      count: overview?.out_of_stock_count,
      helper: 'Balance rows with no stock on hand',
      status: 'OUT_OF_STOCK',
      tone: 'danger',
      icon: Package,
    },
    {
      label: 'Near expiry',
      count: overview?.near_expiry_batches_count,
      helper: 'Distinct lots with stock inside the alert window',
      status: 'NEAR_EXPIRY',
      tone: 'warning',
      icon: AlertTriangle,
    },
    {
      label: 'Expired batches',
      count: overview?.expired_batches_count,
      helper: 'Distinct lots with stock expiring today or earlier',
      status: 'EXPIRED',
      tone: 'danger',
      icon: AlertTriangle,
    },
  ] as const;

  return (
    <>
      <StockOverviewHeaderStrip
        activeLocations={activeLocations}
        legacy={legacy}
        overview={overview}
      />

      {!legacy && (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {cards.map(({ label, count, helper, status, tone, icon: Icon }) => (
            <section
              key={status}
              className="bg-surface border-border hover:border-border-strong flex flex-col gap-3 rounded-lg border p-5 shadow-xs transition-colors duration-150"
            >
              <div className="flex items-center justify-between gap-3">
                <p className="text-body-sm text-text-secondary font-medium">
                  {label}
                </p>
                <span
                  className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-md ${ICON_WELL_CLASSES[tone]}`}
                >
                  <Icon className="h-4 w-4" aria-hidden="true" />
                </span>
              </div>
              {loading ? (
                <Skeleton className="h-8 w-24" />
              ) : (
                <p className="text-metric text-text tabular-nums">
                  {count ?? 'Unavailable'}
                </p>
              )}
              <p className="text-caption text-text-muted grow">{helper}</p>
              <Button
                variant="secondary"
                size="sm"
                aria-label={`View ${label.toLowerCase()} balances`}
                disabled={!overview}
                onClick={() => onViewStatus(status)}
              >
                View balances
              </Button>
            </section>
          ))}
        </div>
      )}

      <StockOverviewBalancesStrip
        partial={partial}
        balances={balances}
        flaggedCount={flaggedCount}
      />
    </>
  );
}
