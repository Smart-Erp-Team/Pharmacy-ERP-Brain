import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Search } from 'lucide-react';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../features/branches';
import type {
  UserRoleFilter,
  UserStatusFilter,
} from '../hooks/useUsersPageState';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { USER_ROLES } from '../schemas/userSchema';

const ROLE_OPTIONS = [
  { value: 'all', label: 'All roles' },
  ...USER_ROLES.map((role) => ({ value: role, label: role })),
] as const;

const STATUS_OPTIONS = [
  { value: 'active', label: 'Active accounts' },
  { value: 'all', label: 'All accounts (include inactive)' },
] as const;

export interface UsersFilterBarProps {
  hasActiveFilters: boolean;
  onResetFilters: () => void;
  searchTerm: string;
  branchFilter: string;
  roleFilter: UserRoleFilter;
  statusFilter: UserStatusFilter;
  branches: readonly Branch[];
  isBranchesLoading?: boolean;
  isBranchesError: boolean;
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  onSearchChange: (value: string) => void;
  onBranchChange: (value: string) => void;
  onRoleChange: (value: string) => void;
  onStatusChange: (value: string) => void;
}

export function UsersFilterBar({
  hasActiveFilters,
  onResetFilters,
  searchTerm,
  branchFilter,
  roleFilter,
  statusFilter,
  branches,
  isBranchesLoading = false,
  isBranchesError,
  isOrgAdmin,
  allowedBranchIds,
  onSearchChange,
  onBranchChange,
  onRoleChange,
  onStatusChange,
}: UsersFilterBarProps) {
  const branchOptions = isOrgAdmin
    ? [
        { value: '', label: 'All branches' },
        ...branches.map((branch) => ({
          value: branch.branch_id,
          label: formatBranchLabel(branch),
        })),
      ]
    : allowedBranchIds.map((branchId) => {
        const matched = branches.find(
          (branch) => branch.branch_id === branchId
        );
        return {
          value: branchId,
          label: matched
            ? formatBranchLabel(matched)
            : isBranchesLoading
              ? 'Loading branch...'
              : `Branch ${branchId.slice(0, 8)}`,
        };
      });

  return (
    <div className="border-border bg-background/40 flex flex-col gap-4 border-b px-5 py-3.5 lg:flex-row lg:flex-wrap lg:items-end">
      <div className="flex-1 lg:min-w-56">
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          label="Search users"
          placeholder="Search by username, employee name, or employee no"
          leadingIcon={<Search className="h-4 w-4" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      </div>
      <div className="lg:w-52 xl:w-60">
        <Select
          label="Branch filter"
          options={branchOptions}
          value={branchFilter}
          hint={isBranchesError ? 'Branch list unavailable' : undefined}
          onChange={(event) => onBranchChange(event.target.value)}
        />
      </div>
      <div className="lg:w-36 xl:w-44">
        <Select
          label="Role filter"
          options={ROLE_OPTIONS}
          value={roleFilter}
          onChange={(event) => onRoleChange(event.target.value)}
        />
      </div>
      <div className="lg:w-48 xl:w-60">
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
