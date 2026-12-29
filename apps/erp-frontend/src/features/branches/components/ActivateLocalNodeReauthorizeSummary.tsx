import { Badge } from '../../../components/ui/Badge';
import { formatNumericDisplay } from '../../../lib/formatCurrencyAmount';
import type { LocalNodeStatus } from '../../../types/api';

export interface ActivateLocalNodeReauthorizeSummaryProps {
  readonly branchSummary: string;
  readonly status: LocalNodeStatus;
}

export function ActivateLocalNodeReauthorizeSummary({
  branchSummary,
  status,
}: ActivateLocalNodeReauthorizeSummaryProps) {
  const pending = formatNumericDisplay(status.pending_outbox_count, {
    maxDecimals: 0,
  });
  const parked = formatNumericDisplay(status.parked_outbox_count, {
    maxDecimals: 0,
  });

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-body-sm text-text-secondary font-semibold">
          Terminal status
        </span>
        <Badge variant="danger" dot>
          Re-authorization needed
        </Badge>
      </div>

      <dl className="border-border bg-background text-body-sm grid grid-cols-1 gap-2 rounded-md border p-3">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Connected branch</dt>
          <dd className="text-text text-right font-semibold">
            {branchSummary}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Pinned Central Office server</dt>
          <dd className="text-text text-right font-mono text-xs">
            {status.cloud_base_url ?? 'Configured on server'}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Pending updates</dt>
          <dd className="text-text font-semibold tabular-nums">
            {pending}
            {status.parked_outbox_count > 0 ? ` · ${parked} parked` : ''}
          </dd>
        </div>
      </dl>
    </>
  );
}
