import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Employee } from '../../../types/api';
import { EmployeeTableRow } from './EmployeeTableRow';
import { EmployeesTableEmptyState } from './EmployeesTableEmptyState';

export interface EmployeesTableProps {
  employees: readonly Employee[];
  getBranchLabel: (branchId: string) => string;
  getEmployeeProtectionReason: (employee: Employee) => string | null;
  isLoading: boolean;
  isUpdating?: boolean;
  isRetrying?: boolean;
  queryError?: ErrorFeedback | null;
  errorMessage?: string | null;
  supportRef?: string;
  togglingEmployeeIds: readonly string[];
  hasActiveFilters: boolean;
  canWrite: boolean;
  onRetry: () => void;
  onResetFilters: () => void;
  onAddEmployee: () => void;
  onEdit: (employee: Employee) => void;
  linkedEmployeeIds?: ReadonlySet<string>;
  onCreateLogin?: (employee: Employee) => void;
  onToggleActive: (employee: Employee, nextActive: boolean) => void;
}

const COLUMNS = [
  { label: 'Employee No', skeleton: 'h-4 w-20' },
  { label: 'Full Name', skeleton: 'h-4 w-36' },
  { label: 'Job Title', skeleton: 'h-4 w-28' },
  { label: 'Home Branch', skeleton: 'h-4 w-40' },
  { label: 'Phone', skeleton: 'h-4 w-24' },
  { label: 'Hire Date', skeleton: 'h-4 w-24' },
  { label: 'Status', skeleton: 'h-5 w-24' },
  { label: 'Actions', skeleton: 'h-8 w-20' },
] as const;

export function EmployeesTable(props: EmployeesTableProps) {
  const {
    employees,
    isLoading,
    isUpdating = false,
    isRetrying = false,
    canWrite,
  } = props;
  const showInitialSkeleton = useDelayedLoading(isLoading);
  const visibleColumns = canWrite
    ? COLUMNS
    : COLUMNS.filter((col) => col.label !== 'Actions');
  const headers = (
    <TableHeader>
      <TableRow>
        {visibleColumns.map((col) => (
          <TableHead alignRight={col.label === 'Actions'} key={col.label}>
            {col.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );

  const resolvedError: ErrorFeedback | null =
    props.queryError ??
    (props.errorMessage
      ? { message: props.errorMessage, supportRef: props.supportRef }
      : null);

  if (resolvedError) {
    return (
      <div className="p-6">
        <ErrorAlert
          title={resolvedError.title ?? 'Could not load employees'}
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
      return (
        <div aria-busy="true" className="min-h-[320px]">
          <Table>{headers}</Table>
        </div>
      );
    }
    return (
      <div
        role="status"
        aria-busy="true"
        aria-label="Loading employees"
        className="min-h-[320px]"
      >
        <Table>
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
      {employees.length === 0 ? (
        <EmployeesTableEmptyState
          hasActiveFilters={props.hasActiveFilters}
          canWrite={canWrite}
          onResetFilters={props.onResetFilters}
          onAddEmployee={props.onAddEmployee}
        />
      ) : (
        <Table>
          {headers}
          <TableBody>
            {employees.map((employee) => (
              <EmployeeTableRow
                key={employee.employee_id}
                employee={employee}
                branchLabel={props.getBranchLabel(employee.branch_id)}
                protectionReason={props.getEmployeeProtectionReason(employee)}
                isToggling={props.togglingEmployeeIds.includes(
                  employee.employee_id
                )}
                canWrite={canWrite}
                hasLogin={
                  props.linkedEmployeeIds?.has(employee.employee_id) ?? false
                }
                onEdit={props.onEdit}
                onCreateLogin={props.onCreateLogin}
                onToggleActive={props.onToggleActive}
              />
            ))}
          </TableBody>
        </Table>
      )}
    </UpdatingSurface>
  );
}
