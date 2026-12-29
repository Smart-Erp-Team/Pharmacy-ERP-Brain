import { KeyRound, LogOut, Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { TableCell } from '../../../components/ui/Table';
import type { User } from '../../../types/api';
import type { UserRowActionGuard } from '../hooks/userEditHelpers';

export interface UserRowActionsCellProps {
  readonly user: User;
  readonly guard: UserRowActionGuard;
  readonly onEdit: (user: User) => void;
  readonly onResetPassword: (user: User) => void;
  readonly onRevokeSessions: (user: User) => void;
  readonly onToggleActive: (user: User, nextActive: boolean) => void;
}

export function UserRowActionsCell({
  user,
  guard,
  onEdit,
  onResetPassword,
  onRevokeSessions,
  onToggleActive,
}: UserRowActionsCellProps) {
  const toggleLabel = user.is_active ? 'Deactivate' : 'Restore';
  const actions = [
    {
      key: 'edit',
      label: 'Edit',
      ariaLabel: 'Edit',
      Icon: Pencil,
      onClick: () => onEdit(user),
      disabled: guard.editDisabled,
      title: guard.editTitle ?? 'Edit user account',
    },
    {
      key: 'reset',
      label: 'Reset',
      ariaLabel: 'Reset password',
      Icon: KeyRound,
      onClick: () => onResetPassword(user),
      disabled: guard.resetDisabled,
      title: guard.resetTitle ?? 'Reset password',
    },
    {
      key: 'revoke',
      label: 'Sign out',
      ariaLabel: 'Revoke sessions',
      Icon: LogOut,
      onClick: () => onRevokeSessions(user),
      disabled: guard.revokeDisabled,
      title: guard.revokeTitle ?? 'Revoke sessions',
      className: 'text-danger! hover:bg-danger-soft! hover:text-danger!',
    },
    {
      key: 'toggle',
      label: toggleLabel,
      ariaLabel: toggleLabel,
      Icon: user.is_active ? PowerOff : RotateCcw,
      onClick: () => onToggleActive(user, !user.is_active),
      disabled: guard.toggleDisabled,
      title: guard.toggleTitle ?? toggleLabel,
      className: user.is_active
        ? 'text-danger! hover:bg-danger-soft! hover:text-danger!'
        : 'text-primary! hover:bg-primary-soft! hover:text-primary!',
    },
  ];

  return (
    <TableCell>
      <div className="flex flex-nowrap items-center justify-end gap-1 whitespace-nowrap">
        {actions.map(
          ({
            key,
            label,
            ariaLabel,
            Icon,
            onClick,
            disabled,
            title,
            className,
          }) => (
            <span key={key} title={title}>
              <Button
                variant="ghost"
                size="xs"
                disabled={disabled}
                aria-label={ariaLabel}
                title={title}
                className={className}
                onClick={onClick}
                leadingIcon={<Icon aria-hidden="true" size={14} />}
              >
                {label}
              </Button>
            </span>
          )
        )}
      </div>
    </TableCell>
  );
}
