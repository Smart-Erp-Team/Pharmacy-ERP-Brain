import { AlertTriangle, Clock, PackageX, ShieldAlert } from 'lucide-react';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardKpiTile } from './DashboardKpiTile';
import {
  buildInventoryStatusPath,
  formatDashboardCount,
} from './dashboardFormatters';

export interface DashboardStockAlertsSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly inventoryPath: string;
  readonly canReadInventory: boolean;
}

/**
 * Clickable Stock Alert KPIs linking directly to server-filtered Inventory
 * views (`?stock_status=LOW_STOCK | OUT_OF_STOCK | NEAR_EXPIRY | EXPIRED`).
 */
export function DashboardStockAlertsSection({
  overview,
  inventoryPath,
  canReadInventory,
}: DashboardStockAlertsSectionProps) {
  return (
    <section
      aria-labelledby="dashboard-stock-alerts-heading"
      className="flex flex-col gap-3"
    >
      <h2
        id="dashboard-stock-alerts-heading"
        className="text-card-title text-text"
      >
        Stock Alerts
      </h2>

      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <DashboardKpiTile
          label="Low Stock"
          value={formatDashboardCount(overview.low_stock_count)}
          icon={AlertTriangle}
          tone={overview.low_stock_count > 0 ? 'warning' : 'neutral'}
          badgeText={overview.low_stock_count > 0 ? 'Attention' : undefined}
          helper="Positive balance rows at or below the reorder point"
          to={
            canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'LOW_STOCK')
              : undefined
          }
        />

        <DashboardKpiTile
          label="Out of Stock"
          value={formatDashboardCount(overview.out_of_stock_count)}
          icon={PackageX}
          tone={overview.out_of_stock_count > 0 ? 'danger' : 'neutral'}
          badgeText={overview.out_of_stock_count > 0 ? 'Critical' : undefined}
          helper="Balance rows with no stock on hand"
          to={
            canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'OUT_OF_STOCK')
              : undefined
          }
        />

        <DashboardKpiTile
          label="Near Expiry"
          value={formatDashboardCount(overview.near_expiry_batches_count)}
          icon={Clock}
          tone={overview.near_expiry_batches_count > 0 ? 'warning' : 'neutral'}
          badgeText={
            overview.near_expiry_batches_count > 0 ? 'Expiring soon' : undefined
          }
          helper="Distinct lots with stock inside the alert window"
          to={
            canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'NEAR_EXPIRY')
              : undefined
          }
        />

        <DashboardKpiTile
          label="Expired Batches"
          value={formatDashboardCount(overview.expired_batches_count)}
          icon={ShieldAlert}
          tone={overview.expired_batches_count > 0 ? 'danger' : 'neutral'}
          badgeText={
            overview.expired_batches_count > 0 ? 'Action required' : undefined
          }
          helper="Distinct lots with stock expiring today or earlier"
          to={
            canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'EXPIRED')
              : undefined
          }
        />
      </div>
    </section>
  );
}
