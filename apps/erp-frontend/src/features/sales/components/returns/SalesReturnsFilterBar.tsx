import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { historyDateFields } from '../../../../lib/dateUtils';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type { Branch } from '../../../branches';
import type { ReturnRefundStatusFilter } from '../../hooks/useSalesReturnsHistoryFilters';
import { SalesDatePresetBar } from '../invoices/SalesDatePresetBar';
import type { SalesDatePresetId } from '../invoices/salesDatePresets';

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

  const dates = historyDateFields(
    fromDate,
    toDate,
    onFromDateChange,
    onToDateChange
  );
  const gridColsClass = showBranchFilter
    ? 'lg:grid-cols-[minmax(160px,1.05fr)_minmax(190px,1.35fr)_minmax(135px,0.9fr)_minmax(135px,0.9fr)_minmax(150px,0.95fr)]'
    : 'lg:grid-cols-[minmax(200px,1.4fr)_minmax(145px,0.9fr)_minmax(145px,0.9fr)_minmax(160px,1fr)]';

  return (
    <div className="border-border bg-background/40 flex flex-col gap-3 border-b px-5 py-3.5">
      <SalesDatePresetBar
        activePreset={activeDatePreset}
        onSelectPreset={onDatePresetSelect}
      />
      <div
        className={`grid grid-cols-1 items-end gap-3 md:grid-cols-2 ${gridColsClass}`}
      >
        {showBranchFilter ? (
          <div className="min-w-0">
            <Select
              label="Branch"
              aria-label="Filter by branch"
              options={branchOptions}
              value={branchId}
              disabled={branchesLoading}
              onChange={(event) => onBranchChange(event.target.value)}
            />
          </div>
        ) : null}

        <div className="min-w-0">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onSearchChange('')}
            label="Search returns"
            aria-label="Search returns"
            placeholder="Search by return or invoice number..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
          />
        </div>

        <div className="min-w-0">
          <Input
            label="From date (UTC)"
            aria-label="From date (UTC)"
            type="date"
            {...dates.from}
          />
        </div>

        <div className="min-w-0">
          <Input
            label="To date (UTC)"
            aria-label="To date (UTC)"
            type="date"
            {...dates.to}
          />
        </div>

        {onRefundStatusChange ? (
          <div className="min-w-0">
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
          </div>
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
