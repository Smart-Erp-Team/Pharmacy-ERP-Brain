import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { historyDateFields } from '../../../../lib/dateUtils';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type { Branch } from '../../../branches';
import type { ReturnRefundStatusFilter } from '../../hooks/useSalesReturnsHistoryFilters';
import { SalesDatePresetBar } from '../invoices/SalesDatePresetBar';
import type { SalesDatePresetId } from '../invoices/salesDatePresets';
import { buildReturnSearchHint } from './returnDisplay';

export interface SalesReturnsFilterBarProps {
  showBranchFilter: boolean;
  allowAll: boolean;
  branches: readonly Branch[];
  branchesLoading: boolean;
  branchId: string;
  searchTerm: string;
  isSearchPending?: boolean;
  searchWindowLimited?: boolean;
  refundStatus?: ReturnRefundStatusFilter;
  fromDate: string;
  toDate: string;
  activeDatePreset: SalesDatePresetId;
  hasActiveFilters: boolean;
  onBranchChange: (value: string) => void;
  onSearchChange: (value: string) => void;
  onRefundStatusChange?: (value: ReturnRefundStatusFilter) => void;
  onFromDateChange: (value: string) => void;
  onToDateChange: (value: string) => void;
  onDatePresetSelect: (preset: SalesDatePresetId) => void;
  onClearFilters: () => void;
}

export function SalesReturnsFilterBar({
  showBranchFilter,
  allowAll,
  branches,
  branchesLoading,
  branchId,
  searchTerm,
  isSearchPending = false,
  searchWindowLimited = false,
  refundStatus = 'ALL',
  fromDate,
  toDate,
  activeDatePreset,
  hasActiveFilters,
  onBranchChange,
  onSearchChange,
  onRefundStatusChange,
  onFromDateChange,
  onToDateChange,
  onDatePresetSelect,
  onClearFilters,
}: SalesReturnsFilterBarProps) {
  const branchOptions: SelectOption[] = [
    ...(allowAll
      ? [
          {
            value: '',
            label: branchesLoading ? 'Loading branches...' : 'All branches',
          },
        ]
      : []),
    ...branches.map((branch) => ({
      value: branch.branch_id,
      label: `${branch.branch_code} — ${branch.name}`,
    })),
  ];

  const dates = historyDateFields(
    fromDate,
    toDate,
    onFromDateChange,
    onToDateChange
  );
  return (
    <div className="border-border bg-background/40 flex flex-col gap-3 border-b px-5 py-3.5">
      <SalesDatePresetBar
        activePreset={activeDatePreset}
        onSelectPreset={onDatePresetSelect}
      />
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 lg:grid-cols-4">
        {showBranchFilter ? (
          <Select
            label="Branch"
            aria-label="Filter by branch"
            options={branchOptions}
            value={branchId}
            disabled={branchesLoading}
            onChange={(event) => onBranchChange(event.target.value)}
          />
        ) : null}

        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          label="Search returns"
          hint={buildReturnSearchHint(isSearchPending, searchWindowLimited)}
          aria-label="Search returns"
          placeholder="Search return #, invoice #, or paste invoice UUID..."
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />

        <Input
          label="From date (UTC)"
          aria-label="From date (UTC)"
          type="date"
          {...dates.from}
        />

        <Input
          label="To date (UTC)"
          aria-label="To date (UTC)"
          type="date"
          {...dates.to}
        />

        {onRefundStatusChange ? (
          <Select
            label="Refund status"
            aria-label="Filter by refund status"
            value={refundStatus}
            options={[
              { value: 'ALL', label: 'All refund statuses' },
              { value: 'NOT_REFUNDED', label: 'Pending Refund' },
              { value: 'REFUNDED', label: 'Refunded' },
            ]}
            onChange={(event) => {
              const val = event.target.value;
              onRefundStatusChange(
                val === 'NOT_REFUNDED' || val === 'REFUNDED' ? val : 'ALL'
              );
            }}
          />
        ) : null}
      </div>

      {hasActiveFilters ? (
        <div className="flex justify-end">
          <ClearFiltersButton onClick={onClearFilters} />
        </div>
      ) : null}
    </div>
  );
}
