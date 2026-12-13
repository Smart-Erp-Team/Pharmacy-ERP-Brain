import { useState } from 'react';
import { ArrowLeftRight, RefreshCw } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { toast } from 'react-toastify';
import { Badge } from '../components/ui/Badge';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  useLocalNodeStatusQuery,
  useSyncLocalNodeMutation,
} from '../lib/api/useLocalNode';
import { PATHS } from '../routes/paths';
import { TerminalSettings } from './TerminalSettings';
import { syncNotice } from './terminalMessages';

/** Topbar node status badges, BranchLocal sync/reset actions, and node switcher. */
export function NodeRuntimeControl() {
  const auth = useAuth();
  const { activeNode, switchNode, runtime, hasAnyRole } = auth;
  const capabilitiesQuery = useCapabilitiesQuery();
  const isLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({
    enabled: isLocal,
    refetchInterval: isLocal ? 15000 : false,
  });
  const syncMutation = useSyncLocalNodeMutation();
  const navigate = useNavigate();
  const [isSwitching, setIsSwitching] = useState(false);

  const status = statusQuery.data;
  const [settings, setSettings] = useState(false);
  const authorizedBranch =
    isLocal &&
    runtime === 'BranchLocal' &&
    auth.isAuthenticated &&
    status?.runtime_mode === 'BranchLocal' &&
    status.is_enrolled &&
    status.organization_id === auth.currentUser?.organization_id &&
    status.branch_id &&
    auth.canAccessBranch(status.branch_id);
  const branchLabel =
    status?.branch_code && status?.branch_name
      ? `BranchLocal: ${status.branch_code} - ${status.branch_name}`
      : 'BranchLocal';
  const nextNode = isLocal ? 'cloud' : 'branchLocal';
  const switchLabel =
    nextNode === 'branchLocal' ? 'Switch to BranchLocal' : 'Switch to Cloud';

  const handleSyncNow = async () => {
    try {
      const res = await syncMutation.mutateAsync();
      const { level, message } = syncNotice(res);
      toast[level](message);
    } catch (error: unknown) {
      toast.error(
        error instanceof Error && error.message.trim()
          ? error.message
          : 'Failed to sync local node.'
      );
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
            {runtime === null ? 'Runtime unavailable' : 'Cloud Hub'}
          </Badge>
          {capabilitiesQuery.data?.stage === 2 ? (
            <Badge variant="info">Stage 2</Badge>
          ) : null}
        </>
      )}
      {authorizedBranch && hasAnyRole(['Admin', 'Pharmacist']) ? (
        <Button
          variant="secondary"
          isLoading={syncMutation.isPending}
          leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={() => void handleSyncNow()}
        >
          Sync Now
        </Button>
      ) : null}

      {authorizedBranch && auth.hasRole('Admin') && status && (
        <>
          <Button variant="ghost" onClick={() => setSettings(true)}>
            Terminal Settings
          </Button>
          {settings && (
            <TerminalSettings
              key={[
                auth.currentUser?.user_id,
                status.branch_id,
                status.branch_code,
              ].join(':')}
              status={status}
              onClose={() => setSettings(false)}
              onSync={() => void handleSyncNow()}
              syncing={syncMutation.isPending}
            />
          )}
        </>
      )}
      <Button
        variant="ghost"
        aria-label={switchLabel}
        disabled={syncMutation.isPending}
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
