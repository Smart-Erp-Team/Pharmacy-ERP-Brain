import { useId } from 'react';
import { Badge } from '../../../components/ui/Badge';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { Branch } from '../../../features/branches';

export interface BranchAccessSelectorProps {
  branches: readonly Branch[];
  selectedBranchIds: readonly string[];
  allowedBranchIds?: readonly string[];
  lockedBranchIds?: readonly string[];
  isLoading: boolean;
  isError: boolean;
  disabled?: boolean;
  error?: string;
  onToggleBranch: (branchId: string) => void;
}

export function BranchAccessSelector({
  branches,
  selectedBranchIds,
  allowedBranchIds,
  lockedBranchIds,
  isLoading,
  isError,
  disabled = false,
  error,
  onToggleBranch,
}: BranchAccessSelectorProps) {
  const generatedId = useId();
  const labelId = `${generatedId}-label`;
  const errorId = `${generatedId}-error`;
  const hintId = `${generatedId}-hint`;
  const selectedSet = new Set(selectedBranchIds);
  const lockedSet = new Set(lockedBranchIds ?? []);
  const allowedSet = allowedBranchIds ? new Set(allowedBranchIds) : null;
  const selectableBranches = branches.filter(
    (branch) =>
      (branch.is_active ||
        selectedSet.has(branch.branch_id) ||
        lockedSet.has(branch.branch_id)) &&
      (allowedSet === null || allowedSet.has(branch.branch_id))
  );
  const describedBy = error ? errorId : hintId;

  return (
    <div className="flex flex-col gap-1.5">
      <span id={labelId} className="text-body-sm text-text font-medium">
        Permitted branches
      </span>

      {isLoading ? (
        <Skeleton className="h-9 w-full" />
      ) : isError && selectableBranches.length === 0 ? (
        <p className="text-body-sm text-text-muted italic">
          Branch options are unavailable. Retry loading branches above.
        </p>
      ) : selectableBranches.length === 0 ? (
        <p className="text-body-sm text-text-muted">
          No active branches available.
        </p>
      ) : (
        <div
          role="group"
          aria-labelledby={labelId}
          aria-describedby={describedBy}
          className="flex flex-wrap gap-2"
        >
          {selectableBranches.map((branch) => {
            const isLocked = lockedSet.has(branch.branch_id);
            const isSelected = isLocked || selectedSet.has(branch.branch_id);
            return (
              <button
                key={branch.branch_id}
                type="button"
                aria-pressed={isSelected}
                disabled={disabled || isLocked}
                onClick={() => {
                  if (!isLocked) {
                    onToggleBranch(branch.branch_id);
                  }
                }}
                className={`text-body-sm focus-visible:ring-primary/30 inline-flex min-h-9 cursor-pointer items-center gap-2 rounded-sm border px-3 py-1.5 transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
                  isSelected
                    ? 'border-primary bg-primary-soft text-primary font-semibold'
                    : 'border-border-strong bg-surface text-text hover:bg-background font-medium shadow-xs'
                }`}
              >
                <span className="font-mono tabular-nums">
                  {branch.branch_code}
                </span>
                <span>
                  {branch.name}
                  {!branch.is_active ? ' (Inactive)' : ''}
                </span>
                {isLocked ? (
                  <Badge variant="info">Home Branch (Required)</Badge>
                ) : null}
              </button>
            );
          })}
        </div>
      )}

      {error ? (
        <p
          id={errorId}
          role="alert"
          className="text-body-sm text-danger font-medium"
        >
          {error}
        </p>
      ) : (
        <p id={hintId} className="text-body-sm text-text-muted">
          Select one or more active branches this user can access.
        </p>
      )}
    </div>
  );
}
