import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import type { Branch } from '../../../types/api';
import { BranchesTableEmptyState } from './BranchesTableEmptyState';
import { BranchTableRow } from './BranchTableRow';

export interface BranchesTableProps {
  branches: readonly Branch[];
  isLoading: boolean;
  isUpdating?: boolean;
  errorTitle?: string;
  errorMessage: string | null;
  supportRef?: string;
  isErrorRetryable?: boolean;
  togglingBranchIds: readonly string[];
  generatingTokenBranchId?: string | null;
  hasActiveFilters: boolean;
  canCreateBranch: boolean;
  canToggleBranchStatus: boolean;
  canEditBranch: (branchId: string) => boolean;
  canIssueEnrollmentToken: (branchId: string) => boolean;
  showActionsWhileLoading: boolean;
  onRetry: () => void;
  onResetFilters: () => void;
  onAddBranch: () => void;
  onEdit: (branch: Branch) => void;
  onToggleActive: (branch: Branch, nextActive: boolean) => void;
  onGenerateToken: (branch: Branch) => void;
}

const BRANCH_COLUMNS = [
  { label: 'Code', skeleton: 'h-4 w-20' },
  { label: 'Branch', skeleton: 'h-4 w-44' },
  { label: 'Location', skeleton: 'h-4 w-28' },
  { label: 'Status', skeleton: 'h-5 w-24' },
  { label: 'Actions', skeleton: 'h-8 w-40' },
] as const;

function renderHeaders(columns: readonly { label: string }[]) {
  return (
    <TableHeader>
      <TableRow>
        {columns.map((col) => (
          <TableHead alignRight={col.label === 'Actions'} key={col.label}>
            {col.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );
}

export function BranchesTable(props: BranchesTableProps) {
  const { branches, isLoading, isUpdating = false, errorMessage } = props;
  const showInitialSkeleton = useDelayedLoading(isLoading);
  const {
    togglingBranchIds,
    generatingTokenBranchId,
    hasActiveFilters,
    canCreateBranch,
  } = props;
  const { canToggleBranchStatus, canEditBranch, canIssueEnrollmentToken } =
    props;

  if (errorMessage) {
    return (
      <div className="p-6">
        <ErrorAlert
          title={props.errorTitle ?? 'Could not load branches'}
          error={{
            message: errorMessage,
            supportRef: props.supportRef,
            isRetryable: props.isErrorRetryable,
          }}
          onRetry={props.isErrorRetryable === false ? undefined : props.onRetry}
        />
      </div>
    );
  }

  if (isLoading) {
    const skeletonColumns = props.showActionsWhileLoading
      ? BRANCH_COLUMNS
      : BRANCH_COLUMNS.filter((col) => col.label !== 'Actions');
    if (!showInitialSkeleton) {
      return (
        <div aria-busy="true" className="min-h-[320px]">
          <Table>{renderHeaders(skeletonColumns)}</Table>
        </div>
      );
    }
    return (
      <div
        role="status"
        aria-busy="true"
        aria-label="Loading branches"
        className="min-h-[320px]"
      >
        <Table>
          {renderHeaders(skeletonColumns)}
          <TableBody>
            {[0, 1, 2, 3].map((row) => (
              <TableRow key={row}>
                {skeletonColumns.map((col) => (
                  <TableCell key={col.label}>
                    <Skeleton className={col.skeleton} />
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
    );
  }

  const showActionsColumn =
    canToggleBranchStatus ||
    branches.some(
      (branch) =>
        canEditBranch(branch.branch_id) ||
        canIssueEnrollmentToken(branch.branch_id)
    );
  const visibleColumns = showActionsColumn
    ? BRANCH_COLUMNS
    : BRANCH_COLUMNS.filter((col) => col.label !== 'Actions');

  return (
    <UpdatingSurface isUpdating={isUpdating}>
      {branches.length === 0 ? (
        <BranchesTableEmptyState
          hasActiveFilters={hasActiveFilters}
          canCreateBranch={canCreateBranch}
          onResetFilters={props.onResetFilters}
          onAddBranch={props.onAddBranch}
        />
      ) : (
        <Table>
          {renderHeaders(visibleColumns)}
          <TableBody>
            {branches.map((branch) => (
              <BranchTableRow
                key={branch.branch_id}
                branch={branch}
                isToggling={togglingBranchIds.includes(branch.branch_id)}
                isGeneratingToken={generatingTokenBranchId === branch.branch_id}
                canToggleStatus={canToggleBranchStatus}
                canEdit={canEditBranch(branch.branch_id)}
                canIssueToken={canIssueEnrollmentToken(branch.branch_id)}
                showActionsColumn={showActionsColumn}
                onEdit={props.onEdit}
                onToggleActive={props.onToggleActive}
                onGenerateToken={props.onGenerateToken}
              />
            ))}
          </TableBody>
        </Table>
      )}
    </UpdatingSurface>
  );
}
