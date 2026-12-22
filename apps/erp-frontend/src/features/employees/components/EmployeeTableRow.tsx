import { Pencil } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { Toggle } from '../../../components/ui/Toggle';
import type { Employee } from '../../../types/api';

export interface EmployeeTableRowProps {
  employee: Employee;
  branchLabel: string;
  isToggling: boolean;
  protectionReason?: string | null;
  canWrite: boolean;
  onEdit: (employee: Employee) => void;
  onToggleActive: (employee: Employee, nextActive: boolean) => void;
}

export function EmployeeTableRow({
  employee,
  branchLabel,
  isToggling,
  protectionReason = null,
  canWrite,
  onEdit,
  onToggleActive,
}: EmployeeTableRowProps) {
  const isToggleDisabled =
    isToggling || (employee.is_active && protectionReason !== null);
  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold">
        {employee.employee_no}
      </TableCell>
      <TableCell>
        <div className="flex flex-col">
          <span className="text-text font-semibold">{employee.full_name}</span>
          {employee.email ? (
            <span className="text-body-sm text-text-muted">
              {employee.email}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell className="text-text-secondary">
        {employee.job_title}
      </TableCell>
      <TableCell className="text-text-secondary">{branchLabel}</TableCell>
      <TableCell className="text-text-secondary">
        {employee.phone ? employee.phone : '—'}
      </TableCell>
      <TableCell className="text-text-secondary">{employee.hired_on}</TableCell>
      <TableCell>
        <div className="flex items-center gap-3">
          <Badge variant={employee.is_active ? 'success' : 'neutral'} dot>
            {employee.is_active ? 'Active' : 'Inactive'}
          </Badge>
          {canWrite ? (
            <span title={protectionReason ?? undefined}>
              <Toggle
                hideLabel
                size="sm"
                label={`Toggle status for ${employee.full_name}`}
                checked={employee.is_active}
                disabled={isToggleDisabled}
                onChange={(nextActive) => onToggleActive(employee, nextActive)}
              />
            </span>
          ) : null}
        </div>
      </TableCell>
      {canWrite ? (
        <TableCell>
          <div className="flex items-center justify-end gap-1 whitespace-nowrap">
            <Button
              variant="ghost"
              size="xs"
              onClick={() => onEdit(employee)}
              leadingIcon={<Pencil className="h-3.5 w-3.5" />}
            >
              Edit
            </Button>
          </div>
        </TableCell>
      ) : null}
    </TableRow>
  );
}
