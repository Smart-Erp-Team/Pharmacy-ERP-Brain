import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import {
  StatusFilterControl,
  type EntityStatusFilter,
} from '../../../components/ui/StatusFilterControl';
import type { Branch } from '../../../features/branches';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';

export type EmployeeStatusFilter = EntityStatusFilter;

export interface EmployeesFilterBarProps {
  hasActiveFilters: boolean;
  onResetFilters: () => void;
  searchTerm: string;
  branchId: string;
  statusFilter: EmployeeStatusFilter;
  branches: readonly Branch[];
  isBranchesError: boolean;
  onSearchChange: (value: string) => void;
  onBranchChange: (value: string) => void;
  onStatusChange: (value: EmployeeStatusFilter) => void;
}

export function EmployeesFilterBar({
  hasActiveFilters,
  onResetFilters,
  searchTerm,
  branchId,
  statusFilter,
  branches,
  isBranchesError,
  onSearchChange,
  onBranchChange,
  onStatusChange,
}: EmployeesFilterBarProps) {
  const branchOptions = [
    { value: '', label: 'All branches' },
    ...branches.map((branch) => ({
      value: branch.branch_id,
      label: formatBranchLabel(branch),
    })),
  ];

  return (
    <div className="border-border bg-background/40 flex flex-col gap-2 border-b px-5 py-3.5">
      <div className="flex flex-col gap-4 sm:flex-row sm:flex-wrap sm:items-end">
        <div className="min-w-56 flex-1">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onSearchChange('')}
            label="Search employees"
            placeholder="Search by name, employee number, role, or email..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
          />
        </div>
        <div className="sm:w-60">
          <Select
            label="Home branch"
            options={branchOptions}
            value={branchId}
            onChange={(event) => onBranchChange(event.target.value)}
          />
        </div>
        <StatusFilterControl
          value={statusFilter}
          onChange={onStatusChange}
          ariaLabel="Employee status filter"
        />
        {hasActiveFilters && <ClearFiltersButton onClick={onResetFilters} />}
      </div>
      {isBranchesError ? (
        <p className="text-caption text-warning font-medium">
          Branch list unavailable — showing employees without branch filter
          options.
        </p>
      ) : null}
    </div>
  );
}
