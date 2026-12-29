import { Badge } from '../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type { User } from '../../../types/api';
import { getUserRowActionGuard } from '../hooks/userEditHelpers';
import type {
  BranchAccessDisplay,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';
import { UserRowActionsCell } from './UserRowActionsCell';

export interface UserTableRowProps {
  user: User;
  employeeDisplay: EmployeeDisplay;
  branchAccessDisplay: BranchAccessDisplay;
  referenceNowMs: number;
  isSelf: boolean;
  canWrite: boolean;
  canManage: boolean;
  hasInactiveBranch: boolean;
  isToggling: boolean;
  onEdit: (user: User) => void;
  onResetPassword: (user: User) => void;
  onRevokeSessions: (user: User) => void;
  onToggleActive: (user: User, nextActive: boolean) => void;
}

export function UserTableRow(props: UserTableRowProps) {
  const { user, employeeDisplay, branchAccessDisplay, referenceNowMs } = props;
  const { isSelf, canWrite, canManage, hasInactiveBranch, isToggling } = props;
  const isLocked =
    user.lockout_end && Date.parse(user.lockout_end) > referenceNowMs;
  const guard = getUserRowActionGuard(user, {
    isSelf,
    canManage,
    hasInactiveBranch,
    isToggling,
  });
  const usePlainBranchLabel =
    user.branch_scope === 'ASSIGNED' && !branchAccessDisplay.isMuted;

  return (
    <TableRow>
      <TableCell className="overflow-hidden">
        <div className="flex min-w-0 flex-col">
          <span
            title={employeeDisplay.primary}
            className={
              employeeDisplay.isUnavailable
                ? 'text-text-muted truncate italic'
                : 'text-text truncate font-semibold'
            }
          >
            {employeeDisplay.primary}
          </span>
          {employeeDisplay.secondary ? (
            <span
              title={employeeDisplay.secondary}
              className="text-body-sm text-text-muted truncate font-mono"
            >
              {employeeDisplay.secondary}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell
        className="text-text overflow-hidden font-sans font-semibold"
        title={user.username}
      >
        <span className="block truncate">{user.username}</span>
      </TableCell>
      <TableCell className="whitespace-nowrap">
        <Badge variant={user.role === 'Admin' ? 'info' : 'neutral'}>
          {user.role}
        </Badge>
      </TableCell>
      <TableCell className="overflow-hidden">
        <div className="flex min-w-0 flex-col items-start gap-1">
          <Badge variant={user.branch_scope === 'ALL' ? 'info' : 'neutral'}>
            {user.branch_scope === 'ALL' ? 'All branches' : 'Selected branches'}
          </Badge>
          <span
            className={`text-body-sm max-w-full truncate ${
              usePlainBranchLabel
                ? 'text-text-secondary font-sans'
                : 'text-text-muted'
            }`}
            title={branchAccessDisplay.label}
          >
            {branchAccessDisplay.label}
          </span>
        </div>
      </TableCell>
      <TableCell>
        <div className="flex flex-col items-start gap-1.5">
          <Badge variant={user.is_active ? 'success' : 'neutral'} dot>
            {user.is_active ? 'Active' : 'Inactive'}
          </Badge>
          {employeeDisplay.isInactive ? (
            <Badge variant="warning">Employee inactive</Badge>
          ) : null}
          {isLocked ? (
            <div className="flex flex-wrap items-center gap-1.5">
              <Badge variant="warning">Temporarily locked</Badge>
              <span className="text-body-sm text-warning font-medium">
                Failed login attempts
              </span>
            </div>
          ) : null}
        </div>
      </TableCell>
      {canWrite ? (
        <UserRowActionsCell
          user={user}
          guard={guard}
          onEdit={props.onEdit}
          onResetPassword={props.onResetPassword}
          onRevokeSessions={props.onRevokeSessions}
          onToggleActive={props.onToggleActive}
        />
      ) : null}
    </TableRow>
  );
}
