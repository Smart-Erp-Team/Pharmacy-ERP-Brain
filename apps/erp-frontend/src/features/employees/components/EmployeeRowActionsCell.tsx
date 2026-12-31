import { Check, KeyRound, Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { TableCell } from '../../../components/ui/Table';
import type { Employee } from '../../../types/api';

export interface EmployeeRowActionsCellProps {
  readonly employee: Employee;
  readonly isToggling: boolean;
  readonly protectionReason: string | null;
  readonly hasLogin: boolean;
  readonly onEdit: (employee: Employee) => void;
  readonly onCreateLogin?: (employee: Employee) => void;
  readonly onToggleActive: (employee: Employee, nextActive: boolean) => void;
}

export function EmployeeRowActionsCell({
  employee,
  isToggling,
  protectionReason,
  hasLogin,
  onEdit,
  onCreateLogin,
  onToggleActive,
}: EmployeeRowActionsCellProps) {
  const isActionDisabled =
    isToggling || (employee.is_active && protectionReason !== null);
  const ToggleIcon = employee.is_active ? PowerOff : RotateCcw;

  return (
    <TableCell>
      <div className="flex items-center justify-end gap-1.5 whitespace-nowrap">
        {onCreateLogin ? (
          <div className="flex w-[112px] shrink-0 items-center justify-end">
            {employee.is_active ? (
              hasLogin ? (
                <span
                  title="This employee already has a login account. Manage it in Login Accounts."
                  className="border-border bg-background text-caption text-text-secondary inline-flex h-7 w-full items-center justify-center gap-1 rounded-sm border px-2 font-medium"
                >
                  <Check
                    className="text-success h-3.5 w-3.5 shrink-0"
                    aria-hidden="true"
                  />
                  Has login
                </span>
              ) : (
                <Button
                  variant="secondary"
                  size="xs"
                  className="w-full justify-center"
                  onClick={() => onCreateLogin(employee)}
                  leadingIcon={
                    <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
                  }
                >
                  Create Login
                </Button>
              )
            ) : (
              <span aria-hidden="true" className="inline-block h-7 w-full" />
            )}
          </div>
        ) : null}
        <Button
          variant="ghost"
          size="xs"
          onClick={() => onEdit(employee)}
          leadingIcon={<Pencil className="h-3.5 w-3.5" aria-hidden="true" />}
        >
          Edit
        </Button>
        <span title={protectionReason ?? undefined}>
          <Button
            variant="ghost"
            size="xs"
            disabled={isActionDisabled}
            className={
              employee.is_active
                ? 'text-danger! hover:bg-danger-soft! hover:text-danger!'
                : 'text-primary! hover:bg-primary-soft! hover:text-primary!'
            }
            leadingIcon={
              <ToggleIcon className="h-3.5 w-3.5" aria-hidden="true" />
            }
            onClick={() => onToggleActive(employee, !employee.is_active)}
          >
            {employee.is_active ? 'Deactivate' : 'Restore'}
          </Button>
        </span>
      </div>
    </TableCell>
  );
}
