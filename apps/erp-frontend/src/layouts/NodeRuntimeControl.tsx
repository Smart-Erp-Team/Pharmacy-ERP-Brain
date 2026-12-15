import { useState } from 'react';
import { createPortal } from 'react-dom';
import { ArrowLeftRight, RefreshCw, Settings } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { canAccessEnrolledBranch } from '../lib/auth/permissions';
import { NodeStatusBadges } from './NodeStatusBadges';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import { tokenStorage } from '../lib/auth/tokenStorage';
import {
  useLocalNodeStatusQuery,
  useSyncLocalNodeMutation,
} from '../lib/api/useLocalNode';
import { PATHS } from '../routes/paths';
import { TerminalSettings } from './TerminalSettings';

/** Topbar node status badges, BranchLocal sync/reset actions, and node switcher. */
export function NodeRuntimeControl() {
  const auth = useAuth();
  const { activeNode, switchNode, hasAnyRole } = auth;
  const isLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({
    enabled: isLocal,
    refetchInterval: isLocal ? 15000 : false,
  });
  const syncMutation = useSyncLocalNodeMutation();
  const navigate = useNavigate();
  const [isSwitching, setIsSwitching] = useState(false);

  const status = statusQuery.isError ? undefined : statusQuery.data;
  const [settingsFor, setSettingsFor] = useState<string | null>(null);
  const authorizedBranch =
    isLocal &&
    !statusQuery.isError &&
    auth.isAuthenticated &&
    canAccessEnrolledBranch(auth.currentUser, status);
  // Discard the dialog if a refresh changes the session, binding or grants.
  const terminalKey =
    authorizedBranch && auth.hasRole('Admin') && status
      ? [
          auth.currentUser?.user_id,
          status.organization_id,
          status.branch_id,
        ].join(':')
      : null;
  if (settingsFor !== null && settingsFor !== terminalKey) setSettingsFor(null);
  const nextNode = isLocal ? 'cloud' : 'branchLocal';
  const switchLabel =
    nextNode === 'branchLocal' ? 'Switch to BranchLocal' : 'Switch to Cloud';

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
    <div className="flex min-w-0 items-center gap-1.5">
      <NodeStatusBadges
        status={status}
        unavailable={statusQuery.isError}
        authorizedBranch={authorizedBranch}
      />
      <span aria-hidden="true" className="bg-border mx-1 h-5 w-px shrink-0" />
      {authorizedBranch && hasAnyRole(['Admin', 'Pharmacist']) ? (
        <Button
          variant="secondary"
          size="sm"
          title="Sync Now"
          aria-label="Sync Now"
          isLoading={syncMutation.isSyncing}
          leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={syncMutation.syncNow}
        >
          <span className="hidden @[1100px]:inline">Sync Now</span>
        </Button>
      ) : null}

      {terminalKey && status && (
        <>
          <Button
            variant="ghost"
            size="sm"
            title="Terminal Settings"
            aria-label="Terminal Settings"
            leadingIcon={<Settings size={15} aria-hidden="true" />}
            onClick={() => setSettingsFor(terminalKey)}
          >
            <span className="hidden @[1100px]:inline">Terminal Settings</span>
          </Button>
          {settingsFor === terminalKey &&
            createPortal(
              <TerminalSettings
                key={status.branch_code}
                status={status}
                onClose={() => setSettingsFor(null)}
                onSync={syncMutation.syncNow}
                syncing={syncMutation.isSyncing}
              />,
              document.body
            )}
        </>
      )}
      <Button
        variant="ghost"
        size="sm"
        title={switchLabel}
        aria-label={switchLabel}
        disabled={syncMutation.isSyncing}
        isLoading={isSwitching}
        leadingIcon={
          <ArrowLeftRight className="h-3.5 w-3.5" aria-hidden="true" />
        }
        onClick={() => void handleSwitchNode()}
      >
        <span className="hidden @[1100px]:inline">{switchLabel}</span>
      </Button>
    </div>
  );
}
