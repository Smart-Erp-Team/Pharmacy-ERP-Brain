import { Badge } from '../components/ui/Badge';
import { useOnlineStatus } from '../hooks/useOnlineStatus';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { useAuth } from '../hooks/useAuth';
import type { LocalNodeStatus } from '../types/api';

interface Props {
  status: LocalNodeStatus | undefined;
  unavailable: boolean;
  authorizedBranch: boolean;
}

export function NodeStatusBadges({
  status,
  unavailable,
  authorizedBranch,
}: Props) {
  const { activeNode, runtime, organizationCode } = useAuth();
  const isLocal = activeNode === 'branchLocal';
  const capabilitiesQuery = useCapabilitiesQuery();
  const online = useOnlineStatus();
  const stage = capabilitiesQuery.isError
    ? 0
    : (capabilitiesQuery.data?.stage ?? 0);
  const branch = [status?.branch_code?.trim(), status?.branch_name?.trim()]
    .filter(Boolean)
    .join(' - ');
  const branchLabel = branch ? 'Branch Terminal: ' + branch : 'Branch Terminal';
  return (
    <>
      <Badge
        variant={isLocal ? 'info' : 'neutral'}
        dot
        className="min-w-24 shrink"
      >
        <span
          className="flex max-w-[200px] min-w-0"
          title={isLocal ? branchLabel : (organizationCode ?? undefined)}
        >
          {isLocal ? (
            <span className="truncate">{branchLabel}</span>
          ) : (
            <>
              {organizationCode && (
                <>
                  <span className="truncate">{organizationCode}</span>
                  <span className="mx-1">·</span>
                </>
              )}
              <span className="shrink-0">
                {runtime === null ? 'Runtime unavailable' : 'Central Office'}
              </span>
            </>
          )}
        </span>
      </Badge>
      {isLocal && status && status.auth_failed && (
        <Badge variant="danger">Re-auth Needed</Badge>
      )}
      {isLocal && status && (
        <Badge
          variant={status.pending_outbox_count > 0 ? 'warning' : 'neutral'}
        >
          {`Pending Sync: ${status.pending_outbox_count}`}
        </Badge>
      )}
      {isLocal && status && status.parked_outbox_count > 0 && (
        <Badge variant="warning">
          {`Parked: ${status.parked_outbox_count}`}
        </Badge>
      )}
      {isLocal && unavailable && (
        <Badge variant="warning">Status unavailable</Badge>
      )}
      {import.meta.env.DEV && stage >= 2 && (
        <Badge variant="info">Stage {stage}</Badge>
      )}
      <span
        role="status"
        className="empty:hidden"
        title="Browser connectivity only. Server and sync status are separate."
      >
        {!online && (
          <Badge variant={isLocal ? 'warning' : 'danger'}>
            {isLocal && authorizedBranch
              ? 'Offline · Local POS Active'
              : 'Offline · Check Connection'}
          </Badge>
        )}
      </span>
    </>
  );
}
