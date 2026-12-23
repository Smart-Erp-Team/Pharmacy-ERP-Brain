import { ChevronDown } from 'lucide-react';
import { useId, useRef } from 'react';
import { RetrySyncConflictModal } from './RetrySyncConflictModal';
import { TerminalSettings } from './TerminalSettings';
import { useWorkspaceStatusPopover } from './useWorkspaceStatusPopover';
import { WorkspaceStatusPanel } from './WorkspaceStatusPanel';

/** Calm single-pill workspace status & actions popover for the topbar. */
export function WorkspaceStatusPopover() {
  const popoverId = useId();
  const containerRef = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const state = useWorkspaceStatusPopover(containerRef, triggerRef);

  return (
    <div ref={containerRef} className="relative shrink-0">
      <button
        ref={triggerRef}
        type="button"
        aria-haspopup="dialog"
        aria-expanded={state.open}
        aria-controls={state.open ? popoverId : undefined}
        onClick={() => state.setOpen((prev) => !prev)}
        className="border-border bg-surface text-body-sm text-text hover:bg-background focus-visible:ring-primary/40 inline-flex h-9 max-w-[340px] cursor-pointer items-center gap-2 rounded-full border px-3 font-medium whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:outline-none"
      >
        <span
          aria-hidden="true"
          className={`h-2 w-2 shrink-0 rounded-full ${state.summary.dotClass}`}
        />
        <span className="truncate">{state.summary.pillLabel}</span>
        <ChevronDown
          className={`text-text-muted h-3.5 w-3.5 shrink-0 transition-transform ${state.open ? 'rotate-180' : ''}`}
          aria-hidden="true"
        />
      </button>

      {state.open ? (
        <WorkspaceStatusPanel
          popoverId={popoverId}
          isLocal={state.isLocal}
          heading={state.summary.heading}
          statusText={state.summary.statusText}
          dotClass={state.summary.dotClass}
          canSyncNow={state.canSyncNow}
          canOpenSettings={state.canOpenSettings}
          canReviewSyncIssues={state.canReviewSyncIssues}
          canSwitchWorkspace={state.canSwitchWorkspace}
          conflictCount={state.conflictCount}
          isSyncing={state.isSyncing}
          isSwitching={state.isSwitching}
          onSyncNow={state.onSyncNow}
          onOpenSettings={state.onOpenSettings}
          onReviewSyncIssues={state.onReviewSyncIssues}
          onSwitchWorkspace={state.onSwitchWorkspace}
        />
      ) : null}

      {state.isSettingsOpen && state.status ? (
        <TerminalSettings
          key={state.status.branch_code}
          status={state.status}
          onClose={state.onCloseSettings}
          onSync={state.onSyncNow}
          syncing={state.isSyncing}
        />
      ) : null}

      {state.isRetryOpen ? (
        <RetrySyncConflictModal open onClose={state.onCloseRetry} />
      ) : null}
    </div>
  );
}
