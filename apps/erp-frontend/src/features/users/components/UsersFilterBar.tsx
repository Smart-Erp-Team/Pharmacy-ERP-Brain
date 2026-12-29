import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { StatusFilterControl } from '../../../components/ui/StatusFilterControl';
import type { Branch } from '../../../features/branches';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import type {
  UserRoleFilter,
  UserStatusFilter,
} from '../hooks/useUsersPageState';
import { USER_ROLES } from '../schemas/userSchema';

const ROLE_OPTIONS = [
  { value: 'all', label: 'All roles' },
  ...USER_ROLES.map((role) => ({ value: role, label: role })),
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
  onStatusChange: (value: UserStatusFilter) => void;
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
    <div className="border-border bg-background/40 flex flex-col gap-2 border-b px-5 py-3.5">
      <div className="flex flex-col gap-4 lg:flex-row lg:flex-wrap lg:items-end">
        <div className="flex-1 lg:min-w-56">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onSearchChange('')}
            label="Search users"
            placeholder="Search by username, employee name, or number..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
          />
        </div>
        <div className="lg:w-48 xl:w-56">
          <Select
            label="Branch filter"
            options={branchOptions}
            value={branchFilter}
            onChange={(event) => onBranchChange(event.target.value)}
          />
        </div>
        <div className="lg:w-36 xl:w-40">
          <Select
            label="Role filter"
            options={ROLE_OPTIONS}
            value={roleFilter}
            onChange={(event) => onRoleChange(event.target.value)}
          />
        </div>
        <StatusFilterControl
          value={statusFilter}
          onChange={onStatusChange}
          ariaLabel="Account status filter"
        />
        {hasActiveFilters && <ClearFiltersButton onClick={onResetFilters} />}
      </div>
      {isBranchesError ? (
        <p className="text-caption text-warning font-medium">
          Branch list unavailable — showing accounts without branch filter
          options.
        </p>
      ) : null}
    </div>
  );
}
