import { RefreshCw } from 'lucide-react';
import { Button } from '../components/ui/Button';
import { Select, type SelectOption } from '../components/ui/Select';

export interface SyncAdminFiltersBarProps {
  branchId: string;
  branchOptions: readonly SelectOption[];
  onBranchChange: (branchId: string) => void;
  statusValue: string;
  statusOptions: readonly SelectOption[];
  onStatusChange: (status: string) => void;
  isRefreshing: boolean;
  disabled?: boolean;
  onRefresh: () => void;
}

export function SyncAdminFiltersBar({
  branchId,
  branchOptions,
  onBranchChange,
  statusValue,
  statusOptions,
  onStatusChange,
  isRefreshing,
  disabled = false,
  onRefresh,
}: SyncAdminFiltersBarProps) {
  return (
    <div className="flex flex-wrap items-end gap-3">
      <div className="min-w-[180px] flex-1">
        <Select
          label="Branch"
          value={branchId}
          disabled={disabled}
          options={branchOptions}
          onChange={(event) => onBranchChange(event.target.value)}
        />
      </div>
      <div className="min-w-[190px]">
        <Select
          label="Status"
          value={statusValue}
          disabled={disabled}
          options={statusOptions}
          onChange={(event) => onStatusChange(event.target.value)}
        />
      </div>
      <Button
        variant="secondary"
        disabled={disabled}
        isLoading={isRefreshing}
        leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
        onClick={onRefresh}
      >
        Refresh
      </Button>
    </div>
  );
}
