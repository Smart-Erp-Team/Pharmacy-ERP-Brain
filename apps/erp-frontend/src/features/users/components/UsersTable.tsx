import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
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
import type { User } from '../../../types/api';
import type {
  BranchAccessDisplay,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';
import { UserTableRow } from './UserTableRow';
import { UsersTableEmptyState } from './UsersTableEmptyState';

export interface UsersTableProps {
  users: readonly User[];
  currentUserId: string | null;
  canWrite: boolean;
  canManageUser: (user: User) => boolean;
  hasInactiveAssignedBranch: (user: User) => boolean;
  getEmployeeDisplay: (employeeId: string) => EmployeeDisplay;
  getBranchAccessDisplay: (user: User) => BranchAccessDisplay;
  referenceNowMs: number;
  isLoading: boolean;
  isUpdating?: boolean;
  isRetrying?: boolean;
  queryError?: ErrorFeedback | null;
  errorMessage?: string | null;
  supportRef?: string;
  togglingUserIds: readonly string[];
  hasActiveFilters: boolean;
  onRetry: () => void;
  onResetFilters: () => void;
  onAddUser: () => void;
  onEdit: (user: User) => void;
  onResetPassword: (user: User) => void;
  onRevokeSessions: (user: User) => void;
  onToggleActive: (user: User, nextActive: boolean) => void;
}

const COLUMNS = [
  { label: 'Employee', skeleton: 'h-4 w-36', width: 'w-[19%]' },
  { label: 'Username', skeleton: 'h-4 w-28', width: 'w-[14%]' },
  { label: 'Role', skeleton: 'h-5 w-20', width: 'w-[9%]' },
  { label: 'Branch Scope', skeleton: 'h-5 w-24', width: 'w-[14%]' },
  { label: 'Account Status', skeleton: 'h-5 w-24', width: 'w-[13%]' },
  { label: 'Actions', skeleton: 'h-8 w-64', width: 'w-[31%]' },
] as const;

export function UsersTable(props: UsersTableProps) {
  const { users, currentUserId, canWrite, canManageUser, isLoading } = props;
  const {
    isUpdating = false,
    isRetrying = false,
    queryError = null,
    errorMessage = null,
    togglingUserIds,
  } = props;
  const showInitialSkeleton = useDelayedLoading(isLoading);
  const visibleColumns = canWrite
    ? COLUMNS
    : COLUMNS.filter((col) => col.label !== 'Actions');

  const headers = (
    <TableHeader>
      <TableRow>
        {visibleColumns.map((col) => (
          <TableHead
            alignRight={col.label === 'Actions'}
            className={col.width}
            key={col.label}
          >
            {col.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );

  const resolvedError: ErrorFeedback | null =
    queryError ??
    (errorMessage
      ? { message: errorMessage, supportRef: props.supportRef }
      : null);

  if (resolvedError) {
    return (
      <div className="p-6">
        <ErrorAlert
          title={resolvedError.title ?? 'Could not load user accounts'}
          error={resolvedError}
          isRetrying={isRetrying}
          onRetry={
            resolvedError.isRetryable === false ? undefined : props.onRetry
          }
        />
      </div>
    );
  }

  if (isLoading) {
    if (!showInitialSkeleton) {
      return <div aria-busy="true" className="min-h-40" />;
    }
    return (
      <div role="status" aria-busy="true" aria-label="Loading user accounts">
        <Table className="min-w-[920px] table-fixed max-xl:[&_td]:px-2 max-xl:[&_th]:px-2">
          {headers}
          <TableBody>
            {[0, 1, 2, 3].map((row) => (
              <TableRow key={row}>
                {visibleColumns.map((col) => (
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

  return (
    <UpdatingSurface isUpdating={isUpdating}>
      {users.length === 0 ? (
        <UsersTableEmptyState
          hasActiveFilters={props.hasActiveFilters}
          canWrite={canWrite}
          onResetFilters={props.onResetFilters}
          onAddUser={props.onAddUser}
        />
      ) : (
        <Table className="min-w-[920px] table-fixed max-xl:[&_td]:px-2 max-xl:[&_th]:px-2">
          {headers}
          <TableBody>
            {users.map((user) => (
              <UserTableRow
                key={user.user_id}
                user={user}
                employeeDisplay={props.getEmployeeDisplay(user.employee_id)}
                branchAccessDisplay={props.getBranchAccessDisplay(user)}
                referenceNowMs={props.referenceNowMs}
                isSelf={currentUserId === user.user_id}
                canWrite={canWrite}
                canManage={canManageUser(user)}
                hasInactiveBranch={props.hasInactiveAssignedBranch(user)}
                isToggling={togglingUserIds.includes(user.user_id)}
                onEdit={props.onEdit}
                onResetPassword={props.onResetPassword}
                onRevokeSessions={props.onRevokeSessions}
                onToggleActive={props.onToggleActive}
              />
            ))}
          </TableBody>
        </Table>
      )}
    </UpdatingSurface>
  );
}
