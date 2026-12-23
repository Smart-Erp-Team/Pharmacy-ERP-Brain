import { AlertTriangle, CalendarRange, Clock, TrendingUp } from 'lucide-react';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardAlertsHeroCard } from './DashboardAlertsHeroCard';
import { DashboardKpiTile } from './DashboardKpiTile';
import {
  buildInventoryStatusPath,
  formatDashboardCurrency,
  formatInvoiceCount,
} from './dashboardFormatters';

export interface DashboardSalesSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesInvoicesPath: string;
  readonly inventoryPath: string;
  readonly canReadSales: boolean;
  readonly canReadInventory: boolean;
  readonly isCashier: boolean;
}

function formatNetSalesValue(amount: number, currencyCode: string): string {
  const formatted = formatDashboardCurrency(amount, currencyCode);
  return amount < 0 ? formatted.replace(/^-/, '−') : formatted;
}

/**
 * Calm 4-card hero summary row: Today's Sales, This Month's Sales (hidden from
 * Cashiers), Stock to Reorder, and Expiry Watch.
 */
export function DashboardSalesSection({
  overview,
  salesInvoicesPath,
  inventoryPath,
  canReadSales,
  canReadInventory,
  isCashier,
}: DashboardSalesSectionProps) {
  const { currency_code: currencyCode, as_of_business_date: businessDate } =
    overview;
  const monthStart = `${businessDate.slice(0, 7)}-01`;
  const todayInvoicesLink = `${salesInvoicesPath}?from_date=${encodeURIComponent(businessDate)}&to_date=${encodeURIComponent(businessDate)}&preset=TODAY`;
  const monthInvoicesLink = `${salesInvoicesPath}?from_date=${encodeURIComponent(monthStart)}&to_date=${encodeURIComponent(businessDate)}&preset=THIS_MONTH`;

  const todayBreakdown = `Gross ${formatDashboardCurrency(
    overview.today_gross_sales,
    currencyCode
  )} · Refunded ${formatDashboardCurrency(
    overview.today_refunded,
    currencyCode
  )}`;

  const monthBreakdown = `Gross ${formatDashboardCurrency(
    overview.month_gross_sales,
    currencyCode
  )} · Refunded ${formatDashboardCurrency(
    overview.month_refunded,
    currencyCode
  )}`;

  const todayTone = overview.today_net_sales < 0 ? 'danger' : 'info';
  const monthTone = overview.month_net_sales < 0 ? 'danger' : 'neutral';
  const gridColsClass = isCashier
    ? 'grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-3'
    : 'grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4';

  return (
    <section aria-label="Workspace summary" className={gridColsClass}>
      <DashboardKpiTile
        label="Today's Sales"
        value={formatNetSalesValue(overview.today_net_sales, currencyCode)}
        icon={TrendingUp}
        tone={todayTone}
        badgeText={
          overview.today_net_sales < 0 ? 'Refunds exceed sales' : undefined
        }
        helper={formatInvoiceCount(overview.today_sales_count)}
        secondaryHelper={todayBreakdown}
        to={canReadSales ? todayInvoicesLink : undefined}
      />

      {!isCashier ? (
        <DashboardKpiTile
          label="This Month's Sales"
          value={formatNetSalesValue(overview.month_net_sales, currencyCode)}
          icon={CalendarRange}
          tone={monthTone}
          badgeText={
            overview.month_net_sales < 0 ? 'Refunds exceed sales' : undefined
          }
          helper={formatInvoiceCount(overview.month_sales_count)}
          secondaryHelper={monthBreakdown}
          to={canReadSales ? monthInvoicesLink : undefined}
        />
      ) : null}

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
