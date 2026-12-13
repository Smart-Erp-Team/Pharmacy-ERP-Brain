import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import type { LocalNodeStatus } from '../../../types/api';

export interface ActivateLocalNodeEnrolledCardProps {
  status: LocalNodeStatus;
  isAuthenticated: boolean;
  loginPath: string;
  homePath: string;
}

const PRIMARY_LINK_CLASS =
  'bg-primary text-body hover:bg-primary-hover focus-visible:ring-primary/40 inline-flex min-h-9 w-full items-center justify-center rounded-sm px-3.5 font-semibold text-white transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none';

function formatBootstrapTime(value: string | null): string {
  if (!value) {
    return 'Unavailable';
  }
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString();
}

export function ActivateLocalNodeEnrolledCard({
  status,
  isAuthenticated,
  loginPath,
  homePath,
}: ActivateLocalNodeEnrolledCardProps) {
  const branchSummary = `${status.branch_code ?? 'Unavailable'} - ${status.branch_name ?? 'Unavailable'}`;
  const destination = isAuthenticated
    ? { to: homePath, label: 'Back to workspace' }
    : { to: loginPath, label: 'Continue to sign in' };

  return (
    <div className="flex flex-col gap-4">
      <Alert variant="success" title="Branch node already enrolled">
        This BranchLocal node is bound to{' '}
        <span className="text-text font-semibold">{branchSummary}</span>.
      </Alert>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-body-sm text-text-secondary font-semibold">
          Sync status
        </span>
        <Badge variant="success" dot>
          Enrolled
        </Badge>
      </div>

      <dl className="border-border bg-background text-body-sm grid grid-cols-1 gap-2 rounded-md border p-3">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Bound branch</dt>
          <dd className="text-text text-right font-semibold">
            {branchSummary}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Pending outbox</dt>
          <dd className="text-text font-mono font-semibold">
            {status.pending_outbox_count}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Last bootstrap</dt>
          <dd className="text-text">
            {formatBootstrapTime(status.last_bootstrap_at)}
          </dd>
        </div>
      </dl>

      <Link to={destination.to} className={PRIMARY_LINK_CLASS}>
        {destination.label}
      </Link>
      <p>
        To unlink or move this terminal to another branch, sign in as an Admin
        and open <strong>Local Node &amp; Sync Settings</strong> from Terminal
        Settings.
      </p>
    </div>
  );
}
