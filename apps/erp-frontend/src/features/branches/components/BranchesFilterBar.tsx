import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import {
  StatusFilterControl,
  type EntityStatusFilter,
} from '../../../components/ui/StatusFilterControl';
import { TableToolbar } from '../../../components/ui/TableToolbar';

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
    <TableToolbar
      search={
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          aria-label="Search branches"
          placeholder="Search by branch code or name..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      }
      filters={
        <>
          <StatusFilterControl
            label=""
            value={statusFilter}
            onChange={onStatusChange}
            ariaLabel="Branch status filter"
          />
          {hasActiveFilters ? (
            <ClearFiltersButton onClick={onResetFilters} />
          ) : null}
        </>
      }
    />
  );
}
