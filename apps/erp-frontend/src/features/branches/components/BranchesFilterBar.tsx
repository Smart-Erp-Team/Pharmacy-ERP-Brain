import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import {
  StatusFilterControl,
  type EntityStatusFilter,
} from '../../../components/ui/StatusFilterControl';

export type BranchStatusFilter = EntityStatusFilter;

export interface BranchesFilterBarProps {
  hasActiveFilters: boolean;
  onResetFilters: () => void;
  searchTerm: string;
  statusFilter: BranchStatusFilter;
  onSearchChange: (value: string) => void;
  onStatusChange: (value: BranchStatusFilter) => void;
}

export function BranchesFilterBar({
  hasActiveFilters,
  onResetFilters,
  searchTerm,
  statusFilter,
  onSearchChange,
  onStatusChange,
}: BranchesFilterBarProps) {
  return (
    <div className="border-border bg-background/40 flex flex-col gap-4 border-b px-5 py-3.5 sm:flex-row sm:flex-wrap sm:items-end">
      <div className="min-w-56 flex-1">
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          label="Search branches"
          placeholder="Search by branch code or name"
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      </div>
      <StatusFilterControl
        value={statusFilter}
        onChange={onStatusChange}
        ariaLabel="Branch status filter"
      />
      {hasActiveFilters && <ClearFiltersButton onClick={onResetFilters} />}
    </div>
  );
}
