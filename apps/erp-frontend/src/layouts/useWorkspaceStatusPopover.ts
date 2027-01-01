import { useEffect, useState, type RefObject } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { useOnlineStatus } from '../hooks/useOnlineStatus';
import {
  useLocalNodeStatusQuery,
  useSyncConflictsQuery,
  useSyncLocalNodeMutation,
} from '../lib/api/useLocalNode';
import { canAccessEnrolledBranch, canRetrySync } from '../lib/auth/permissions';
import {
  PATHS,
  normalizePathname,
  resolvePostNodeSwitchPath,
} from '../routes/paths';
import { buildWorkspaceStatusSummary } from './workspaceStatusMeta';

export function useWorkspaceStatusPopover(
  containerRef: RefObject<HTMLDivElement | null>,
  triggerRef: RefObject<HTMLButtonElement | null>
) {
  const auth = useAuth();
  const { activeNode, switchNode, hasAnyRole, hasRole } = auth;
  const isLocal = activeNode === 'branchLocal';
  const online = useOnlineStatus();
  const location = useLocation();
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  const [isSwitching, setIsSwitching] = useState(false);
  const [settingsFor, setSettingsFor] = useState<string | null>(null);

  const statusQuery = useLocalNodeStatusQuery({
    enabled: isLocal,
    refetchInterval: isLocal ? 15000 : false,
  });
  const syncMutation = useSyncLocalNodeMutation();
  const status = statusQuery.isError ? undefined : statusQuery.data;
  const authorizedBranch =
    isLocal &&
    !statusQuery.isError &&
    auth.isAuthenticated &&
    canAccessEnrolledBranch(auth.currentUser, status);

  const terminalKey =
    authorizedBranch && hasRole('Admin') && status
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

  const countQuery = useSyncConflictsQuery(
    { status: 'CONFLICT', page: 1, page_size: 1 },
    { enabled: Boolean(retrySyncKey), refetchInterval: 60_000 }
  );
  const conflictCount = retrySyncKey ? (countQuery.data?.total_count ?? 0) : 0;

  useEffect(() => () => setSettingsFor(null), [terminalKey]);

  useEffect(() => {
    if (!open) return;
    const onPointerDown = (event: MouseEvent) => {
      if (
        event.target instanceof Node &&
        !containerRef.current?.contains(event.target)
      ) {
        setOpen(false);
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        setOpen(false);
        triggerRef.current?.focus();
      }
    };
    document.addEventListener('mousedown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('mousedown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [open, containerRef, triggerRef]);

  const handleSwitchNode = async () => {
    if (isSwitching || auth.isSwitchingNode || syncMutation.isSyncing) return;
    const target = isLocal ? 'cloud' : 'branchLocal';
    const currentPath = `${normalizePathname(location.pathname)}${location.search}`;
    setOpen(false);
    setIsSwitching(true);
    try {
      if (!auth.hasNodeSession(target)) navigate(PATHS.LOGIN);
      await switchNode(target);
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

  const summary = buildWorkspaceStatusSummary({
    isLocal,
    online,
    statusError: statusQuery.isError,
    authorizedBranch,
    branchName: status?.branch_name,
    branchCode: status?.branch_code,
    pendingCount: status?.pending_outbox_count ?? 0,
    parkedCount: status?.parked_outbox_count ?? 0,
    authFailed: status?.auth_failed === true,
    conflictHalted: status?.conflict_halted === true,
    lastSyncErrorMessage: status?.last_sync_error_message,
    organizationCode: auth.organizationCode,
    canRetrySync: Boolean(retrySyncKey),
    conflictCount,
  });

  return {
    isLocal,
    open,
    setOpen,
    summary,
    status,
    conflictCount,
    canSyncNow: authorizedBranch && hasAnyRole(['Admin', 'Pharmacist']),
    canOpenSettings: Boolean(terminalKey && status),
    canReviewSyncIssues: Boolean(retrySyncKey),
    canSwitchWorkspace: hasRole('Admin'),
    isSyncing: syncMutation.isSyncing,
    isSwitching: isSwitching || auth.isSwitchingNode,
    isSettingsOpen: settingsFor !== null && settingsFor === terminalKey,
    onSyncNow: () => syncMutation.syncNow(),
    onOpenSettings: () => {
      setOpen(false);
      if (terminalKey) setSettingsFor(terminalKey);
    },
    onCloseSettings: () => setSettingsFor(null),
    onReviewSyncIssues: () => {
      setOpen(false);
      if (retrySyncKey) navigate(`${PATHS.AUDIT}?tab=sync`);
    },
    onSwitchWorkspace: () => void handleSwitchNode(),
  };
}
