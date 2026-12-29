import { Check, KeyRound, Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { formatIsoDate } from '../../../lib/dateUtils';
import type { Employee } from '../../../types/api';

export interface EmployeeTableRowProps {
  employee: Employee;
  branchLabel: string;
  isToggling: boolean;
  protectionReason?: string | null;
  canWrite: boolean;
  hasLogin?: boolean;
  onEdit: (employee: Employee) => void;
  onCreateLogin?: (employee: Employee) => void;
  onToggleActive: (employee: Employee, nextActive: boolean) => void;
}

export function EmployeeTableRow({
  employee,
  branchLabel,
  isToggling,
  protectionReason = null,
  canWrite,
  hasLogin = false,
  onEdit,
  onCreateLogin,
  onToggleActive,
}: EmployeeTableRowProps) {
  const isActionDisabled =
    isToggling || (employee.is_active && protectionReason !== null);

  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold whitespace-nowrap">
        {employee.employee_no}
      </TableCell>
      <TableCell>
        <div className="flex max-w-[220px] flex-col">
          <span
            className="text-text truncate font-semibold"
            title={employee.full_name}
          >
            {employee.full_name}
          </span>
          {employee.email ? (
            <span
              className="text-body-sm text-text-muted truncate"
              title={employee.email}
            >
              {employee.email}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell
        className="text-text-secondary max-w-[160px] truncate"
        title={employee.job_title}
      >
        {employee.job_title}
      </TableCell>
      <TableCell
        className="text-text-secondary max-w-[180px] truncate"
        title={branchLabel}
      >
        {branchLabel}
      </TableCell>
      <TableCell className="text-text-secondary whitespace-nowrap tabular-nums">
        {employee.phone ? employee.phone : '—'}
      </TableCell>
      <TableCell
        className="text-text-secondary whitespace-nowrap tabular-nums"
        title={employee.hired_on}
      >
        {formatIsoDate(employee.hired_on, employee.hired_on)}
      </TableCell>
      <TableCell>
        <Badge variant={employee.is_active ? 'success' : 'neutral'} dot>
          {employee.is_active ? 'Active' : 'Inactive'}
        </Badge>
      </TableCell>
      {canWrite ? (
        <TableCell>
          <div className="flex items-center justify-end gap-1.5 whitespace-nowrap">
            {onCreateLogin ? (
              <div className="flex w-[112px] shrink-0 items-center justify-end">
                {employee.is_active ? (
                  hasLogin ? (
                    <span
                      title="This employee already has a login account. Manage it in Login Accounts."
                      className="border-border bg-background text-caption text-text-secondary inline-flex h-7 w-full items-center justify-center gap-1 rounded-[var(--radius-sm)] border px-2 font-medium"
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
                  <span
                    aria-hidden="true"
                    className="inline-block h-7 w-full"
                  />
                )}
              </div>
            ) : null}
            <Button
              variant="ghost"
              size="xs"
              onClick={() => onEdit(employee)}
              leadingIcon={
                <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
              }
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
                  employee.is_active ? (
                    <PowerOff className="h-3.5 w-3.5" aria-hidden="true" />
                  ) : (
                    <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />
                  )
                }
                onClick={() => onToggleActive(employee, !employee.is_active)}
              >
                {employee.is_active ? 'Deactivate' : 'Restore'}
              </Button>
            </span>
          </div>
        </TableCell>
      ) : null}
    </TableRow>
  );
}
