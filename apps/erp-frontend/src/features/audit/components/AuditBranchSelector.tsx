import { useId } from 'react';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Select, type SelectOption } from '../../../components/ui/Select';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';

export interface AuditBranchSelectorProps {
  readonly branchesError: ErrorFeedback | null;
  readonly isPending: boolean;
  readonly isFetching: boolean;
  readonly branchOptions: readonly SelectOption[];
  readonly selectedBranchId: string;
  readonly onRetry: () => void;
  readonly onSelectBranch: (branchId: string) => void;
}

const LOADING_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Loading branches...' },
];

export function AuditBranchSelector({
  branchesError,
  isPending,
  isFetching,
  branchOptions,
  selectedBranchId,
  onRetry,
  onSelectBranch,
}: AuditBranchSelectorProps) {
  const selectId = useId();
  const showSelector = isPending || branchOptions.length > 0;

  return (
    <>
      {branchesError ? (
        <ErrorAlert
          title={branchesError.title ?? 'Unable to load branches'}
          error={branchesError}
          isRetrying={isFetching}
          onRetry={branchesError.isRetryable ? onRetry : undefined}
        />
      ) : null}
      {showSelector ? (
        <div className="border-border bg-surface flex flex-wrap items-center gap-3 rounded-lg border px-4 py-3 shadow-xs">
          <label
            htmlFor={selectId}
            className="text-body-sm text-text-secondary shrink-0 font-medium"
          >
            Branch
          </label>
          <div className="w-full max-w-xs">
            <Select
              id={selectId}
              options={isPending ? LOADING_OPTIONS : branchOptions}
              value={isPending ? '' : selectedBranchId}
              disabled={isPending}
              onChange={(event) => {
                if (!isPending) onSelectBranch(event.target.value);
              }}
            />
          </div>
        </div>
      ) : null}
    </>
  );
}
