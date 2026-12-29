import { KeyRound, LogOut, Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type { User } from '../../../types/api';
import { getUserRowActionGuard } from '../hooks/userEditHelpers';
import type {
  BranchAccessDisplay,
  EmployeeDisplay,
} from '../hooks/useUsersPageState';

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
  const { onEdit, onResetPassword, onRevokeSessions, onToggleActive } = props;
  const isLocked =
    user.lockout_end && Date.parse(user.lockout_end) > referenceNowMs;
  const guard = getUserRowActionGuard(user, {
    isSelf,
    canManage,
    hasInactiveBranch,
    isToggling,
  });
  const actions = [
    {
      label: 'Edit',
      Icon: Pencil,
      onClick: () => onEdit(user),
      disabled: guard.editDisabled,
      title: guard.editTitle,
    },
    {
      label: 'Reset password',
      Icon: KeyRound,
      onClick: () => onResetPassword(user),
      disabled: guard.resetDisabled,
      title: guard.resetTitle,
    },
    {
      label: 'Revoke sessions',
      Icon: LogOut,
      onClick: () => onRevokeSessions(user),
      disabled: guard.revokeDisabled,
      title: guard.revokeTitle,
      className: 'text-danger! hover:bg-danger-soft! hover:text-danger!',
    },
    {
      label: user.is_active ? 'Deactivate' : 'Restore',
      Icon: user.is_active ? PowerOff : RotateCcw,
      onClick: () => onToggleActive(user, !user.is_active),
      disabled: guard.toggleDisabled,
      title: guard.toggleTitle,
      className: user.is_active
        ? 'text-danger! hover:bg-danger-soft! hover:text-danger!'
        : 'text-primary! hover:bg-primary-soft! hover:text-primary!',
    },
  ];
  const usePlainBranchLabel =
    user.branch_scope === 'ASSIGNED' && !branchAccessDisplay.isMuted;

  return (
    <TableRow>
      <TableCell>
        <div className="flex max-w-[200px] flex-col">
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
            <span className="text-body-sm text-text-muted truncate font-mono">
              {employeeDisplay.secondary}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell className="text-text font-sans font-semibold whitespace-nowrap">
        {user.username}
      </TableCell>
      <TableCell className="whitespace-nowrap">
        <Badge variant={user.role === 'Admin' ? 'info' : 'neutral'}>
          {user.role}
        </Badge>
      </TableCell>
      <TableCell>
        <div className="flex flex-col items-start gap-1">
          <Badge variant={user.branch_scope === 'ALL' ? 'info' : 'neutral'}>
            {user.branch_scope === 'ALL' ? 'All branches' : 'Selected branches'}
          </Badge>
          <span
            className={`text-body-sm max-w-[180px] truncate ${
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
        <TableCell>
          <div className="flex flex-wrap items-center justify-end gap-1 whitespace-nowrap">
            {actions.map(
              ({ label, Icon, onClick, disabled, title, className }) => (
                <span key={label} title={title}>
                  <Button
                    variant="ghost"
                    size="xs"
                    disabled={disabled}
                    title={title}
                    className={className}
                    onClick={onClick}
                    leadingIcon={
                      <Icon
                        className="hidden 2xl:block"
                        aria-hidden="true"
                        size={14}
                      />
                    }
                  >
                    {label}
                  </Button>
                </span>
              )
            )}
          </div>
        </TableCell>
      ) : null}
    </TableRow>
  );
}
