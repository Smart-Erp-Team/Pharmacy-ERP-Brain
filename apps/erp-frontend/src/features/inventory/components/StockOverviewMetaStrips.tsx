import { MapPin } from 'lucide-react';
import type {
  NormalizedDashboardOverview,
  StockBalance,
} from '../../../types/api';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';

export interface StockOverviewHeaderStripProps {
  readonly activeLocations?: number;
  readonly legacy: boolean;
  readonly overview?: NormalizedDashboardOverview;
}

export function StockOverviewHeaderStrip({
  activeLocations,
  legacy,
  overview,
}: StockOverviewHeaderStripProps) {
  return (
    <div className="border-border bg-surface text-body-sm text-text-secondary flex flex-wrap items-center gap-x-5 gap-y-2 rounded-lg border px-4 py-3 tabular-nums shadow-xs">
      <span className="inline-flex items-center gap-2">
        <span className="bg-primary-soft text-primary flex h-7 w-7 items-center justify-center rounded-sm">
          <MapPin className="h-3.5 w-3.5" aria-hidden="true" />
        </span>
        <span>
          Active storage locations{' '}
          <strong className="text-text font-semibold">
            {activeLocations ?? 'Unavailable'}
          </strong>
        </span>
      </span>
      {!legacy && (
        <>
          <span>
            Active products across the organization{' '}
            <strong className="text-text font-semibold">
              {overview?.active_products_count ?? 'Unavailable'}
            </strong>
          </span>
          {overview && (
            <span>Business date {overview.as_of_business_date}</span>
          )}
        </>
      )}
    </div>
  );
}

export interface StockOverviewBalancesStripProps {
  readonly partial: boolean;
  readonly balances?: readonly StockBalance[];
  readonly flaggedCount?: number;
}

export function StockOverviewBalancesStrip({
  partial,
  balances,
  flaggedCount,
}: StockOverviewBalancesStripProps) {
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
    <div className="border-border bg-surface text-body-sm text-text-secondary flex flex-wrap items-center gap-x-5 gap-y-1.5 rounded-lg border px-4 py-3 tabular-nums shadow-xs">
      <strong className="text-text font-semibold">
        {partial ? 'Current balance page' : 'Branch balances'}
      </strong>
      <span>
        Products with stock{' '}
        <strong className="text-text font-semibold">
          {stocked ?? 'Unavailable'}
        </strong>
      </span>
      <span>
        Sellable available base units{' '}
        <strong className="text-text font-semibold">
          {units ?? 'Unavailable'}
        </strong>
      </span>
      <span>
        Held or expired lots{' '}
        <strong className="text-text font-semibold">
          {flaggedCount ?? 'Unavailable'}
        </strong>
      </span>
    </div>
  );
}
