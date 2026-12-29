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
      {isPending ? (
        <div className="w-full max-w-xs">
          <Select
            label="Branch"
            options={LOADING_OPTIONS}
            value=""
            disabled
            onChange={() => {}}
          />
        </div>
      ) : branchOptions.length > 0 ? (
        <div className="w-full max-w-xs">
          <Select
            label="Branch"
            options={branchOptions}
            value={selectedBranchId}
            onChange={(event) => onSelectBranch(event.target.value)}
          />
        </div>
      ) : null}
    </>
  );
}
