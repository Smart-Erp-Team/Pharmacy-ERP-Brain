import { useState } from 'react';
import { ArrowLeftRight, RefreshCw, RotateCcw } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { toast } from 'react-toastify';
import { Badge } from '../components/ui/Badge';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  useLocalNodeStatusQuery,
  useResetLocalNodeMutation,
  useSyncLocalNodeMutation,
} from '../lib/api/useLocalNode';
import { PATHS } from '../routes/paths';
import type { ApiNodeTarget } from '../types/ui';

const errMsg = (error: unknown, fallback: string): string =>
  error instanceof Error && error.message.trim() ? error.message : fallback;

/** Topbar node status badges, BranchLocal sync/reset actions, and node switcher. */
export function NodeRuntimeControl() {
  const { activeNode, switchNode, runtime, hasAnyRole } = useAuth();
  const capabilitiesQuery = useCapabilitiesQuery();
  const isLocal = activeNode === 'branchLocal' || runtime === 'BranchLocal';
  const statusQuery = useLocalNodeStatusQuery({
    enabled: isLocal,
    refetchInterval: activeNode === 'branchLocal' ? 15000 : false,
  });
  const syncMutation = useSyncLocalNodeMutation();
  const resetMutation = useResetLocalNodeMutation();
  const navigate = useNavigate();
  const [isSwitching, setIsSwitching] = useState(false);

  const status = statusQuery.data;
  const branchLabel =
    status?.branch_code && status?.branch_name
      ? `BranchLocal: ${status.branch_code} - ${status.branch_name}`
      : 'BranchLocal';
  const cloudLabel =
    runtime === null && activeNode === 'cloud'
      ? 'Runtime unavailable'
      : 'Cloud Hub';
  const nextNode: ApiNodeTarget =
    activeNode === 'branchLocal' ? 'cloud' : 'branchLocal';
  const switchLabel =
    nextNode === 'branchLocal' ? 'Switch to BranchLocal' : 'Switch to Cloud';

  const handleSyncNow = async () => {
    try {
      const res = await syncMutation.mutateAsync();
      if (res.conflict_halted) {
        toast.warning(
          'Sync halted on conflict; resolve head-of-line operation from Cloud Sync Admin.'
        );
      } else if (res.had_transient_failure) {
        toast.warning(
          'Cloud temporarily unreachable; pending items remain queued.'
        );
      } else {
        toast.success(
          `Synced ${res.synced_operations_count} operation(s); ${res.pending_outbox_count} pending.`
        );
      }
    } catch (error: unknown) {
      toast.error(errMsg(error, 'Failed to sync local node.'));
    }
  };

  const handleReset = async () => {
    try {
      await resetMutation.mutateAsync();
      toast.info('Local node reset to unenrolled state.');
      navigate(PATHS.ACTIVATE_BRANCH);
    } catch (error: unknown) {
      toast.error(errMsg(error, 'Failed to reset local node.'));
    }
  };

  const handleSwitchNode = async () => {
    setIsSwitching(true);
    try {
      await switchNode(nextNode);
      if (!tokenStorage.getAccessToken(nextNode)) navigate(PATHS.LOGIN);
    } finally {
      setIsSwitching(false);
    }
  };

  return (
    <div className="flex items-center gap-2">
      {isLocal ? (
        <>
          <Badge variant="info" dot>
            {branchLabel}
          </Badge>
          {status ? (
            <Badge
              variant={status.pending_outbox_count > 0 ? 'warning' : 'neutral'}
            >
              {`Pending Sync: ${status.pending_outbox_count}`}
            </Badge>
          ) : null}
        </>
      ) : (
        <>
          <Badge variant="neutral" dot>
            {cloudLabel}
          </Badge>
          {capabilitiesQuery.data?.stage === 2 ? (
            <Badge variant="info">Stage 2</Badge>
          ) : null}
        </>
      )}
      {isLocal && hasAnyRole(['Admin', 'Pharmacist']) ? (
        <Button
          variant="secondary"
          isLoading={syncMutation.isPending}
          leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={() => void handleSyncNow()}
        >
          Sync Now
        </Button>
      ) : null}
      {import.meta.env.DEV && activeNode === 'branchLocal' ? (
        <Button
          variant="ghost"
          isLoading={resetMutation.isPending}
          leadingIcon={<RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={() => void handleReset()}
        >
          Reset
        </Button>
      ) : null}
      <Button
        variant="ghost"
        aria-label={switchLabel}
        isLoading={isSwitching}
        leadingIcon={
          <ArrowLeftRight className="h-3.5 w-3.5" aria-hidden="true" />
        }
        onClick={() => void handleSwitchNode()}
      >
        {switchLabel}
      </Button>
    </div>
  );
}
