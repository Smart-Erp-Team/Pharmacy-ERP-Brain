import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import {
  formatBranchLabel,
  formatNumericDisplay,
} from '../../../lib/formatCurrencyAmount';
import type { LocalNodeStatus } from '../../../types/api';

export interface ActivateLocalNodeEnrolledCardProps {
  status: LocalNodeStatus;
  isAuthenticated: boolean;
  loginPath: string;
  homePath: string;
}

export function ActivateLocalNodeEnrolledCard({
  status,
  isAuthenticated,
  loginPath,
  homePath,
}: ActivateLocalNodeEnrolledCardProps) {
  const branchSummary = formatBranchLabel({
    branch_code: status.branch_code,
    name: status.branch_name,
  });
  const destination = isAuthenticated
    ? { to: homePath, label: 'Back to workspace' }
    : { to: loginPath, label: 'Continue to sign in' };

  return (
    <div className="flex flex-col gap-4">
      <Alert variant="success" title="Branch Terminal already activated">
        This Branch Terminal is connected to{' '}
        <span className="text-text font-semibold">{branchSummary}</span>.
      </Alert>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-body-sm text-text-secondary font-semibold">
          Sync status
        </span>
        <Badge variant="success" dot>
          Activated
        </Badge>
      </div>

      <dl className="border-border bg-background/60 divide-border/70 text-body-sm divide-y rounded-md border px-3.5">
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Connected branch</dt>
          <dd className="text-text text-right font-semibold">
            {branchSummary}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Pending updates</dt>
          <dd className="text-text font-sans font-semibold tabular-nums">
            {formatNumericDisplay(status.pending_outbox_count, {
              maxDecimals: 0,
            })}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3 py-2.5">
          <dt className="text-text-muted">Last full sync</dt>
          <dd className="text-text tabular-nums">
            {formatUtcTimestamp(status.last_bootstrap_at)}
          </dd>
        </div>
      </dl>

      <Link
        to={destination.to}
        className={buttonVariants({ variant: 'primary', fullWidth: true })}
      >
        {destination.label}
      </Link>
      <p className="border-border bg-background/60 text-caption text-text-secondary rounded-md border p-3 leading-relaxed">
        To disconnect or move this terminal to another branch, sign in as an
        Admin and open{' '}
        <strong className="text-text">Branch Terminal Settings</strong> from the
        workspace status menu.
      </p>
    </div>
  );
}
