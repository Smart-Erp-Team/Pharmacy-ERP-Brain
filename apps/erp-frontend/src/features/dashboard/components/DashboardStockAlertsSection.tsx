import { AlertTriangle, Clock } from 'lucide-react';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardAlertsHeroCard } from './DashboardAlertsHeroCard';
import { buildInventoryStatusPath } from './dashboardFormatters';

export interface DashboardStockAlertsSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly inventoryPath: string;
  readonly canReadInventory: boolean;
}

/**
 * Grouped stock-alert hero cards linking to server-filtered Inventory views
 * using uppercase `stock_status` query parameters.
 */
export function DashboardStockAlertsSection({
  overview,
  inventoryPath,
  canReadInventory,
}: DashboardStockAlertsSectionProps) {
  return (
    <section
      aria-label="Stock and expiry alerts"
      className="grid grid-cols-1 gap-4 sm:grid-cols-2"
    >
      <DashboardAlertsHeroCard
        label="Stock to Reorder"
        subtitle="Medicines running low or out of stock."
        icon={AlertTriangle}
        pills={[
          {
            label: 'Low stock',
            count: overview.low_stock_count,
            tone: 'warning',
            to: canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'LOW_STOCK')
              : undefined,
          },
          {
            label: 'Out of stock',
            count: overview.out_of_stock_count,
            tone: 'danger',
            to: canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'OUT_OF_STOCK')
              : undefined,
          },
        ]}
      />
      <DashboardAlertsHeroCard
        label="Expiry Watch"
        subtitle="Batches nearing or past expiry."
        icon={Clock}
        pills={[
          {
            label: 'Expiring soon',
            count: overview.near_expiry_batches_count,
            tone: 'warning',
            to: canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'NEAR_EXPIRY')
              : undefined,
          },
          {
            label: 'Expired',
            count: overview.expired_batches_count,
            tone: 'danger',
            to: canReadInventory
              ? buildInventoryStatusPath(inventoryPath, 'EXPIRED')
              : undefined,
          },
        ]}
      />
    </section>
  );
}
