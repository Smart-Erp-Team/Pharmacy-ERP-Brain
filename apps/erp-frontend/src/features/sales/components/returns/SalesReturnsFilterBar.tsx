import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import { TableToolbar } from '../../../../components/ui/TableToolbar';
import type { Branch } from '../../../branches';
import type { ReturnRefundStatusFilter } from '../../hooks/useSalesReturnsHistoryFilters';
import { SalesDateRangeInputs } from '../SalesDateRangeInputs';
import { SalesDatePresetBar } from '../invoices/SalesDatePresetBar';
import type { SalesDatePresetId } from '../invoices/salesDatePresets';

const REFUND_STATUS_OPTIONS: readonly SelectOption[] = [
  { value: 'ALL', label: 'All refund statuses' },
  { value: 'NOT_REFUNDED', label: 'Pending Refund' },
  { value: 'REFUNDED', label: 'Refunded' },
];

export interface SalesReturnsFilterBarProps {
  showBranchFilter: boolean;
  allowAll: boolean;
  branches: readonly Branch[];
  branchesLoading: boolean;
  branchId: string;
  searchTerm: string;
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

  return (
    <TableToolbar
      className="rounded-t-none"
      search={
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          aria-label="Search returns"
          placeholder="Search by return or invoice number..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      }
      filters={
        <>
          {showBranchFilter ? (
            <div className="min-w-[160px]">
              <Select
                aria-label="Filter by branch"
                options={branchOptions}
                value={branchId}
                disabled={branchesLoading}
                onChange={(event) => onBranchChange(event.target.value)}
              />
            </div>
          ) : null}
          {onRefundStatusChange ? (
            <div className="min-w-[164px]">
              <Select
                aria-label="Filter by refund status"
                value={refundStatus}
                options={REFUND_STATUS_OPTIONS}
                onChange={(event) => {
                  const val = event.target.value;
                  onRefundStatusChange(
                    val === 'NOT_REFUNDED' || val === 'REFUNDED' ? val : 'ALL'
                  );
                }}
              />
            </div>
          ) : null}
          <SalesDateRangeInputs
            fromDate={fromDate}
            toDate={toDate}
            onFromDateChange={onFromDateChange}
            onToDateChange={onToDateChange}
          />
          {hasActiveFilters ? (
            <ClearFiltersButton onClick={onClearFilters} />
          ) : null}
        </>
      }
      secondaryRow={
        <SalesDatePresetBar
          activePreset={activeDatePreset}
          onSelectPreset={onDatePresetSelect}
        />
      }
    />
  );
}
