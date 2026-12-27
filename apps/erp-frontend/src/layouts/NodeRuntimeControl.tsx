import { useEffect, useState } from 'react';
import { ArrowLeftRight, RefreshCw, Settings } from 'lucide-react';
import { useLocation, useNavigate } from 'react-router-dom';
import { canAccessEnrolledBranch, canRetrySync } from '../lib/auth/permissions';
import { NodeStatusBadges } from './NodeStatusBadges';
import { Button } from '../components/ui/Button';
import { useAuth } from '../hooks/useAuth';
import {
  useLocalNodeStatusQuery,
  useSyncLocalNodeMutation,
} from '../lib/api/useLocalNode';
import {
  PATHS,
  normalizePathname,
  resolvePostNodeSwitchPath,
} from '../routes/paths';
import { CloudRetrySyncAction } from './CloudRetrySyncAction';
import { TerminalSettings } from './TerminalSettings';

/** Topbar node status badges, BranchLocal sync/reset actions, Cloud sync retry, and node switcher. */
export function NodeRuntimeControl() {
  const auth = useAuth();
  const { activeNode, switchNode, hasAnyRole } = auth;
  const isLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({
    enabled: isLocal,
    refetchInterval: isLocal ? 15000 : false,
  });
  const syncMutation = useSyncLocalNodeMutation();
  const location = useLocation();
  const navigate = useNavigate();
  const [isSwitching, setIsSwitching] = useState(false);

  const status = statusQuery.isError ? undefined : statusQuery.data;
  const [settingsFor, setSettingsFor] = useState<string | null>(null);
  const authorizedBranch =
    isLocal &&
    !statusQuery.isError &&
    auth.isAuthenticated &&
    canAccessEnrolledBranch(auth.currentUser, status);
  // Derive open state against current session/binding so refreshes automatically close dialogs.
  const terminalKey =
    authorizedBranch && auth.hasRole('Admin') && status
      ? [
          auth.currentUser?.user_id,
          status.organization_id,
          status.branch_id,
        ].join(':')
      : null;
  const retrySyncKey =
    !isLocal &&
    auth.isAuthenticated &&
    canRetrySync(auth.runtime, auth.currentUser)
      ? [auth.currentUser?.organization_id, auth.currentUser?.user_id].join(':')
      : null;
  const isSettingsOpen = settingsFor !== null && settingsFor === terminalKey;

  // Permanently clear open dialog marker whenever the bound key changes so
  // revoking and later restoring access never re-opens a dismissed dialog.
  useEffect(() => {
    return () => {
      setSettingsFor(null);
    };
  }, [terminalKey]);
  const nextNode = isLocal ? 'cloud' : 'branchLocal';
  const switchLabel =
    nextNode === 'branchLocal' ? 'Switch to BranchLocal' : 'Switch to Cloud';

  const handleSwitchNode = async () => {
    if (isSwitching || auth.isSwitchingNode || syncMutation.isSyncing) return;
    const target = nextNode;
    const currentPath = `${normalizePathname(location.pathname)}${location.search}`;
    setIsSwitching(true);
    try {
      // Navigate immediately when target has no stored session so ProtectedRoute
      // does not flash SessionRecovery or redirect jarringly.
      if (!auth.hasNodeSession(target)) {
        navigate(PATHS.LOGIN);
      }
      await switchNode(target);
      // Read live store state after await rather than closing over pre-switch auth.
      if (!auth.getIsAuthenticated() || !auth.hasNodeSession(target)) {
        navigate(PATHS.LOGIN, { replace: true });
      } else {
        const nextPath = resolvePostNodeSwitchPath(
          location.pathname,
          location.search,
          target
        );
        if (nextPath !== currentPath) {
          navigate(nextPath, { replace: true });
        }
      }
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

      <CloudRetrySyncAction retrySyncKey={retrySyncKey} />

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
          {isSettingsOpen ? (
            <TerminalSettings
              key={status.branch_code}
              status={status}
              onClose={() => setSettingsFor(null)}
              onSync={syncMutation.syncNow}
              syncing={syncMutation.isSyncing}
            />
          ) : null}
        </>
      )}
      <Button
        variant="ghost"
        size="sm"
        title={switchLabel}
        aria-label={switchLabel}
        disabled={syncMutation.isSyncing || isSwitching || auth.isSwitchingNode}
        isLoading={isSwitching || auth.isSwitchingNode}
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
