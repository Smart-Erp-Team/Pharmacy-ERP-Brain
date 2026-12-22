import { CalendarRange, Package, TrendingUp } from 'lucide-react';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardKpiTile } from './DashboardKpiTile';
import {
  formatDashboardCount,
  formatDashboardCurrency,
  formatInvoiceCount,
} from './dashboardFormatters';

export interface DashboardSalesSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesInvoicesPath: string;
  readonly productsPath: string;
  readonly canReadSales: boolean;
  readonly canReadInventory: boolean;
}

function formatNetSalesValue(amount: number, currencyCode: string): string {
  const formatted = formatDashboardCurrency(amount, currencyCode);
  return amount < 0 ? formatted.replace(/^-/, '−') : formatted;
}

/**
 * Live sales revenue & active catalog KPIs (`today_net_sales`,
 * `month_net_sales`, and `active_products_count`).
 */
export function DashboardSalesSection({
  overview,
  salesInvoicesPath,
  productsPath,
  canReadSales,
  canReadInventory,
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

  return (
    <section
      aria-labelledby="dashboard-sales-heading"
      className="flex flex-col gap-3"
    >
      <h2 id="dashboard-sales-heading" className="text-card-title text-text">
        Sales Summary
      </h2>

      <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
        <DashboardKpiTile
          label="Sales Today"
          value={formatNetSalesValue(overview.today_net_sales, currencyCode)}
          icon={TrendingUp}
          tone={todayTone}
          badgeText={overview.today_net_sales < 0 ? 'Net negative' : undefined}
          helper={formatInvoiceCount(overview.today_sales_count)}
          secondaryHelper={todayBreakdown}
          to={canReadSales ? todayInvoicesLink : undefined}
        />

        <DashboardKpiTile
          label="Sales This Month"
          value={formatNetSalesValue(overview.month_net_sales, currencyCode)}
          icon={CalendarRange}
          tone={monthTone}
          badgeText={overview.month_net_sales < 0 ? 'Net negative' : undefined}
          helper={formatInvoiceCount(overview.month_sales_count)}
          secondaryHelper={monthBreakdown}
          to={canReadSales ? monthInvoicesLink : undefined}
        />

        <DashboardKpiTile
          label="Active Catalog Products"
          value={formatDashboardCount(overview.active_products_count)}
          icon={Package}
          tone="neutral"
          helper="Active products available in the catalog"
          to={canReadInventory ? productsPath : undefined}
        />
      </div>
    </section>
  );
}
