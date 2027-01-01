import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import {
  formatBranchLabel,
  formatNumericDisplay,
} from '../../../lib/formatCurrencyAmount';
import type { ActivateLocalNodeResult } from '../../../types/api';

export interface ActivateLocalNodeSuccessCardProps {
  result: ActivateLocalNodeResult;
  isAuthenticated: boolean;
  loginPath: string;
  homePath: string;
}

const fmtInt = (count: number) =>
  formatNumericDisplay(count, { maxDecimals: 0 });

export function ActivateLocalNodeSuccessCard({
  result,
  isAuthenticated,
  loginPath,
  homePath,
}: ActivateLocalNodeSuccessCardProps) {
  const branchLabel = formatBranchLabel({
    branch_code: result.branch_code,
    name: result.branch_name,
  });
  const syncedMetrics: ReadonlyArray<{ label: string; count: number }> = [
    { label: 'Employees', count: result.employees_synced },
    { label: 'Users', count: result.users_synced },
    { label: 'Categories', count: result.categories_synced },
    { label: 'Products', count: result.products_synced },
    { label: 'Product UOMs', count: result.product_uoms_synced },
    { label: 'Locations', count: result.locations_synced },
    { label: 'Inventory batches', count: result.inventory_batches_synced },
    { label: 'Stock balances', count: result.stock_balances_synced },
    { label: 'Sales orders', count: result.sales_orders_synced },
    { label: 'Sales invoices', count: result.sales_invoices_synced },
    { label: 'Payments', count: result.sales_payments_synced },
    { label: 'Returns', count: result.sales_returns_synced },
    { label: 'Refunds', count: result.sales_refunds_synced },
    { label: 'Inventory transactions', count: result.inventory_txns_synced },
    { label: 'Reorder rules', count: result.reorder_rules_synced },
  ];

  const destination = isAuthenticated
    ? { to: homePath, label: 'Back to workspace' }
    : { to: loginPath, label: 'Continue to sign in' };

  return (
    <div className="flex flex-col gap-4">
      <Alert
        variant={result.bootstrap_applied ? 'success' : 'warning'}
        title="Branch Terminal activated"
      >
        This Branch Terminal is connected to{' '}
        <span className="text-text font-semibold">{branchLabel}</span> and{' '}
        {result.bootstrap_applied
          ? 'the stock and sales history snapshot was applied.'
          : 'the snapshot was not applied.'}{' '}
        Counts describe the snapshot. Pending updates can affect local totals.
      </Alert>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-body-sm text-text-secondary font-semibold">
          Terminal status
        </span>
        <Badge variant="success" dot>
          Activated
        </Badge>
      </div>

      <p className="border-primary/20 bg-primary-soft/50 text-body-sm text-text rounded-md border px-3.5 py-2.5 font-medium tabular-nums">
        Synced {fmtInt(result.products_synced)} medicines ·{' '}
        {fmtInt(result.inventory_batches_synced)} stock batches ·{' '}
        {fmtInt(result.users_synced)} staff accounts
      </p>

      <dl className="border-border bg-background/60 divide-border/70 text-body-sm divide-y rounded-md border px-3.5">
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Organization</dt>
          <dd className="text-text font-mono font-semibold">
            {result.organization_code}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Branch</dt>
          <dd className="text-text text-right font-semibold">{branchLabel}</dd>
        </div>
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Central Office address</dt>
          <dd className="text-text font-mono break-all">
            {result.cloud_base_url}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Credential expires</dt>
          <dd className="text-text tabular-nums">
            {formatUtcTimestamp(result.credential_expires_at)}
          </dd>
        </div>
      </dl>

      <details className="border-border bg-surface rounded-md border p-3.5">
        <summary className="text-body-sm text-text-secondary hover:text-text focus-visible:ring-primary/30 cursor-pointer rounded-sm font-semibold transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none">
          Show technical sync summary
        </summary>
        <dl className="mt-3 grid grid-cols-2 gap-2 sm:grid-cols-3">
          {syncedMetrics.map((metric) => (
            <div
              key={metric.label}
              className="border-border bg-background/60 flex flex-col gap-0.5 rounded-sm border px-2.5 py-2"
            >
              <dt className="text-caption text-text-muted">{metric.label}</dt>
              <dd className="text-card-title text-text font-sans tabular-nums">
                {fmtInt(metric.count)}
              </dd>
            </div>
          ))}
        </dl>
      </details>

      <Link
        to={destination.to}
        className={buttonVariants({ variant: 'primary', fullWidth: true })}
      >
        {destination.label}
      </Link>
    </div>
  );
}
