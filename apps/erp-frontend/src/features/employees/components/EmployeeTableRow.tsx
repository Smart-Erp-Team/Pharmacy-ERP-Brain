import { Badge } from '../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { formatIsoDate } from '../../../lib/dateUtils';
import type { Employee } from '../../../types/api';
import { EmployeeRowActionsCell } from './EmployeeRowActionsCell';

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
  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold whitespace-nowrap tabular-nums">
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
        {employee.phone || '—'}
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
        <EmployeeRowActionsCell
          employee={employee}
          isToggling={isToggling}
          protectionReason={protectionReason}
          hasLogin={hasLogin}
          onEdit={onEdit}
          onCreateLogin={onCreateLogin}
          onToggleActive={onToggleActive}
        />
      ) : null}
    </TableRow>
  );
}
