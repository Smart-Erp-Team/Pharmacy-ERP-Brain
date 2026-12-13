import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import type { ActivateLocalNodeResult } from '../../../types/api';

export interface ActivateLocalNodeSuccessCardProps {
  result: ActivateLocalNodeResult;
  isAuthenticated: boolean;
  loginPath: string;
  homePath: string;
}

const PRIMARY_LINK_CLASS =
  'bg-primary text-body hover:bg-primary-hover focus-visible:ring-primary/40 inline-flex min-h-9 w-full items-center justify-center rounded-sm px-3.5 font-semibold text-white transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none';

function formatTimestamp(iso: string): string {
  const parsed = new Date(iso);
  return Number.isNaN(parsed.getTime()) ? iso : parsed.toLocaleString();
}

export function ActivateLocalNodeSuccessCard({
  result,
  isAuthenticated,
  loginPath,
  homePath,
}: ActivateLocalNodeSuccessCardProps) {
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
        title="Branch terminal activated"
      >
        This BranchLocal node is bound to{' '}
        <span className="text-text font-semibold">
          {result.branch_code} — {result.branch_name}
        </span>{' '}
        and{' '}
        {result.bootstrap_applied
          ? 'the inventory and sales history snapshot was applied.'
          : 'the snapshot was not applied.'}{' '}
        Counts describe the snapshot. Pending operations can affect local
        totals.
      </Alert>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-body-sm text-text-secondary font-semibold">
          Node binding
        </span>
        <Badge variant="success" dot>
          Enrolled
        </Badge>
      </div>

      <dl className="border-border bg-background text-body-sm grid grid-cols-1 gap-2 rounded-md border p-3">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Organization</dt>
          <dd className="text-text font-mono font-semibold">
            {result.organization_code}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Branch</dt>
          <dd className="text-text text-right font-semibold">
            {result.branch_code} · {result.branch_name}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Cloud Hub URL</dt>
          <dd className="text-text font-mono break-all">
            {result.cloud_base_url}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Credential expires</dt>
          <dd className="text-text">
            {formatTimestamp(result.credential_expires_at)}
          </dd>
        </div>
      </dl>

      <div className="flex flex-col gap-2">
        <h2 className="text-body-sm text-text-secondary font-semibold">
          Bootstrap snapshot counts
        </h2>
        <dl className="grid grid-cols-2 gap-2 sm:grid-cols-3">
          {syncedMetrics.map((metric) => (
            <div
              key={metric.label}
              className="border-border bg-background flex flex-col gap-0.5 rounded-sm border px-2.5 py-2"
            >
              <dt className="text-caption text-text-muted">{metric.label}</dt>
              <dd className="text-card-title text-text font-mono">
                {metric.count}
              </dd>
            </div>
          ))}
        </dl>
      </div>

      <Link to={destination.to} className={PRIMARY_LINK_CLASS}>
        {destination.label}
      </Link>
    </div>
  );
}
