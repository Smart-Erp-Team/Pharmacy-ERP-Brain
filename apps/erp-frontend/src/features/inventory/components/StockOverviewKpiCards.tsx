import { AlertTriangle, Boxes, MapPin, Package } from 'lucide-react';
import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';
import { Button } from '../../../components/ui/Button';
import type {
  InventoryStockStatusFilter,
  NormalizedDashboardOverview,
  StockBalance,
} from '../../../types/api';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';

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
      icon: Boxes,
    },
    {
      label: 'Out of stock',
      count: overview?.out_of_stock_count,
      helper: 'Balance rows with no stock on hand',
      status: 'OUT_OF_STOCK',
      icon: Package,
    },
    {
      label: 'Near expiry',
      count: overview?.near_expiry_batches_count,
      helper: 'Distinct lots with stock inside the alert window',
      status: 'NEAR_EXPIRY',
      icon: AlertTriangle,
    },
    {
      label: 'Expired batches',
      count: overview?.expired_batches_count,
      helper: 'Distinct lots with stock expiring today or earlier',
      status: 'EXPIRED',
      icon: AlertTriangle,
    },
  ] as const;
  const stocked =
    balances &&
    new Set(
      balances
        .filter((row) => row.on_hand_qty_base > 0)
        .map((row) => row.product_id)
    ).size;
  const units =
    balances &&
    formatNumericDisplay(
      balances.reduce((sum, row) => sum + row.available_qty_base, 0),
      { maxDecimals: 4 }
    );
  return (
    <>
      <div className="text-body-sm text-text-secondary flex flex-wrap items-center gap-4">
        <span className="inline-flex items-center gap-1">
          <MapPin className="h-4 w-4" aria-hidden="true" />
          Active storage locations{' '}
          <strong>{activeLocations ?? 'Unavailable'}</strong>
        </span>
        {!legacy && (
          <>
            <span>
              Active products across the organization{' '}
              <strong>
                {overview?.active_products_count ?? 'Unavailable'}
              </strong>
            </span>
            {overview && (
              <span>Business date {overview.as_of_business_date}</span>
            )}
          </>
        )}
      </div>
      {!legacy && (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {cards.map(({ label, count, helper, status, icon: Icon }) => (
            <Card key={status} className="flex flex-col gap-2 p-4">
              <div className="flex items-center justify-between gap-3">
                <p className="text-body-sm text-text-secondary font-semibold">
                  {label}
                </p>
                <Icon className="text-text-muted h-4 w-4" aria-hidden="true" />
              </div>
              {loading ? (
                <Skeleton className="h-7 w-24" />
              ) : (
                <p className="text-metric text-text font-bold tracking-tight tabular-nums">
                  {count ?? 'Unavailable'}
                </p>
              )}
              <p className="text-caption text-text-muted grow">{helper}</p>
              <Button
                variant="secondary"
                aria-label={'View ' + label.toLowerCase() + ' balances'}
                disabled={!overview}
                onClick={() => onViewStatus(status)}
              >
                View balances
              </Button>
            </Card>
          ))}
        </div>
      )}
      <div className="text-body-sm text-text-secondary flex flex-wrap items-center gap-4">
        <strong>{partial ? 'Current balance page' : 'Branch balances'}</strong>
        <span>
          Products with stock <strong>{stocked ?? 'Unavailable'}</strong>
        </span>
        <span>
          Sellable available base units{' '}
          <strong>{units ?? 'Unavailable'}</strong>
        </span>
        <span>
          Held or expired lots <strong>{flaggedCount ?? 'Unavailable'}</strong>
        </span>
      </div>
    </>
  );
}
