import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Search } from 'lucide-react';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';

export type EmployeeStatusFilter = 'active' | 'all';

const STATUS_OPTIONS = [
  { value: 'active', label: 'Active employees' },
  { value: 'all', label: 'All employees (include inactive)' },
] as const;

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
  onStatusChange: (value: string) => void;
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
      label: `${branch.branch_code} — ${branch.name}`,
    })),
  ];

  return (
    <div className="border-border bg-background/40 flex flex-col gap-4 border-b px-5 py-3.5 sm:flex-row sm:items-end">
      <div className="flex-1">
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          label="Search employees"
          placeholder="Search by name, employee number, role, or email..."
          leadingIcon={<Search className="h-4 w-4" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      </div>
      <div className="sm:w-64">
        <Select
          label="Home branch"
          options={branchOptions}
          value={branchId}
          hint={isBranchesError ? 'Branch list unavailable' : undefined}
          onChange={(event) => onBranchChange(event.target.value)}
        />
      </div>
      <div className="sm:w-64">
        <Select
          label="Status filter"
          options={STATUS_OPTIONS}
          value={statusFilter}
          onChange={(event) => onStatusChange(event.target.value)}
        />
      </div>
      {hasActiveFilters && <ClearFiltersButton onClick={onResetFilters} />}
    </div>
  );
}
