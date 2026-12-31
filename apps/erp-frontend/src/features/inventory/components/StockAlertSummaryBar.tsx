import { AlertTriangle, Clock, PackageX, ShieldAlert } from 'lucide-react';
import type { InventoryStockStatusFilter } from '../../../types/api';
import { useBranchStockOverview } from '../hooks/useInventoryBranchSelector';

export interface StockAlertSummaryBarProps {
  readonly branchId: string;
  readonly activeStatus: InventoryStockStatusFilter | '';
  readonly onSelectStatus: (status: InventoryStockStatusFilter | '') => void;
}

interface AlertChipConfig {
  readonly status: InventoryStockStatusFilter;
  readonly label: string;
  readonly count: number;
  readonly tone: 'warning' | 'danger';
  readonly icon: typeof AlertTriangle;
}

const ACTIVE_CHIP_CLASSES: Readonly<Record<'warning' | 'danger', string>> = {
  warning: 'border-warning bg-warning-soft text-warning ring-1 ring-warning/30',
  danger: 'border-danger bg-danger-soft text-danger ring-1 ring-danger/30',
};

const IDLE_CHIP_CLASSES =
  'border-border bg-surface text-text-secondary hover:border-border-strong hover:text-text';

/**
 * 4-chip stock health filter bar powered by `useBranchStockOverview(branchId)`.
 * Gracefully hides chip counts on Stage 1 or error so fake `(0)` counts never appear.
 */
export function StockAlertSummaryBar({
  branchId,
  activeStatus,
  onSelectStatus,
}: StockAlertSummaryBarProps) {
  const overviewQuery = useBranchStockOverview(branchId);
  const overview = overviewQuery.data;

  if (!overviewQuery.supported || overviewQuery.isError || !overview) {
    return null;
  }

  const chips: readonly AlertChipConfig[] = [
    {
      status: 'LOW_STOCK',
      label: 'Low stock',
      count: overview.low_stock_count,
      tone: 'warning',
      icon: AlertTriangle,
    },
    {
      status: 'OUT_OF_STOCK',
      label: 'Out of stock',
      count: overview.out_of_stock_count,
      tone: 'danger',
      icon: PackageX,
    },
    {
      status: 'NEAR_EXPIRY',
      label: 'Expiring soon',
      count: overview.near_expiry_batches_count,
      tone: 'warning',
      icon: Clock,
    },
    {
      status: 'EXPIRED',
      label: 'Expired',
      count: overview.expired_batches_count,
      tone: 'danger',
      icon: ShieldAlert,
    },
  ];

  return (
    <div
      role="group"
      aria-label="Stock alert filters"
      className="flex flex-wrap items-center gap-2"
    >
      {chips.map(({ status, label, count, tone, icon: Icon }) => {
        const isActive = activeStatus === status;
        const countClass =
          count > 0
            ? tone === 'danger'
              ? 'text-danger'
              : 'text-warning'
            : 'text-text-muted';
        return (
          <button
            key={status}
            type="button"
            aria-pressed={isActive}
            onClick={() => onSelectStatus(isActive ? '' : status)}
            className={`text-caption focus-visible:ring-primary/30 inline-flex cursor-pointer items-center gap-1.5 rounded-sm border px-2.5 py-1.5 font-semibold shadow-xs transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none ${
              isActive ? ACTIVE_CHIP_CLASSES[tone] : IDLE_CHIP_CLASSES
            }`}
          >
            <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            <span>{label}</span>
            <span
              className={`font-bold tabular-nums ${isActive ? '' : countClass}`}
            >
              {count}
            </span>
          </button>
        );
      })}
    </div>
  );
}
