import {
  AlertTriangle,
  ArrowLeftRight,
  KeyRound,
  RefreshCw,
  Settings,
} from 'lucide-react';
import { Button } from '../components/ui/Button';

export interface WorkspaceStatusPanelProps {
  popoverId: string;
  isLocal: boolean;
  heading: string;
  statusText: string;
  dotClass: string;
  canSyncNow: boolean;
  canOpenSettings: boolean;
  canReviewSyncIssues: boolean;
  canSwitchWorkspace: boolean;
  authFailed?: boolean;
  conflictCount: number;
  isSyncing: boolean;
  isSwitching: boolean;
  onSyncNow: () => void;
  onOpenSettings: () => void;
  onReviewSyncIssues: () => void;
  onSwitchWorkspace: () => void;
}

export function WorkspaceStatusPanel({
  popoverId,
  isLocal,
  heading,
  statusText,
  dotClass,
  canSyncNow,
  canOpenSettings,
  canReviewSyncIssues,
  canSwitchWorkspace,
  authFailed = false,
  conflictCount,
  isSyncing,
  isSwitching,
  onSyncNow,
  onOpenSettings,
  onReviewSyncIssues,
  onSwitchWorkspace,
}: WorkspaceStatusPanelProps) {
  const hasActions =
    canSyncNow || canOpenSettings || canReviewSyncIssues || canSwitchWorkspace;

  return (
    <div
      id={popoverId}
      role="dialog"
      aria-label="Workspace status and actions"
      className="border-border bg-surface absolute top-full right-0 z-30 mt-2 w-72 rounded-md border p-3 shadow-md"
    >
      <div className="border-border flex flex-col gap-1 border-b pb-2.5">
        <div className="flex items-center gap-2">
          <span
            aria-hidden="true"
            className={`h-2 w-2 shrink-0 rounded-full ${dotClass}`}
          />
          <span
            className="text-body-sm text-text truncate font-semibold"
            title={heading}
          >
            {heading}
          </span>
        </div>
        <p className="text-caption text-text-secondary pl-4 leading-relaxed">
          {statusText}
        </p>
      </div>

      {hasActions ? (
        <div className="mt-2.5 flex flex-col gap-1.5">
          {canSyncNow ? (
            <Button
              variant="secondary"
              size="sm"
              fullWidth
              className="justify-start"
              isLoading={isSyncing}
              disabled={isSyncing || isSwitching}
              leadingIcon={
                <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={onSyncNow}
            >
              Sync Now
            </Button>
          ) : null}

          {canReviewSyncIssues ? (
            <Button
              variant={conflictCount > 0 ? 'primary' : 'secondary'}
              size="sm"
              fullWidth
              className="justify-start"
              leadingIcon={
                <AlertTriangle className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={onReviewSyncIssues}
            >
              {conflictCount > 0
                ? `Review Sync Issues (${conflictCount > 99 ? '99+' : conflictCount})`
                : 'Review Sync Issues'}
            </Button>
          ) : null}

          {canOpenSettings ? (
            <Button
              variant={authFailed ? 'primary' : 'ghost'}
              size="sm"
              fullWidth
              className="justify-start"
              leadingIcon={
                authFailed ? (
                  <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
                ) : (
                  <Settings className="h-3.5 w-3.5" aria-hidden="true" />
                )
              }
              onClick={onOpenSettings}
            >
              {authFailed ? 'Re-authorize Terminal' : 'Terminal Settings'}
            </Button>
          ) : null}

          {canSwitchWorkspace ? (
            <Button
              variant="ghost"
              size="sm"
              fullWidth
              className="justify-start"
              disabled={isSyncing || isSwitching}
              isLoading={isSwitching}
              leadingIcon={
                <ArrowLeftRight className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={onSwitchWorkspace}
            >
              {isLocal
                ? 'Switch to Central Office'
                : 'Switch to Branch Terminal'}
            </Button>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
