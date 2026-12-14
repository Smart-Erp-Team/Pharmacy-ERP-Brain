import { historyDateFields } from '../../../../lib/dateUtils';
import { RotateCcw } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import type { Branch } from '../../../branches';
import { SalesDatePresetBar } from '../invoices/SalesDatePresetBar';
import type { SalesDatePresetId } from '../invoices/salesDatePresets';

export interface SalesReturnsFilterBarProps {
  showBranchFilter: boolean;
  allowAll: boolean;
  branches: readonly Branch[];
  branchesLoading: boolean;
  branchId: string;
  invoiceId: string;
  invalidInvoiceId: boolean;
  fromDate: string;
  toDate: string;
  activeDatePreset: SalesDatePresetId;
  hasActiveFilters: boolean;
  onBranchChange: (value: string) => void;
  onInvoiceIdChange: (value: string) => void;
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
  invoiceId,
  invalidInvoiceId,
  fromDate,
  toDate,
  activeDatePreset,
  hasActiveFilters,
  onBranchChange,
  onInvoiceIdChange,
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
    <div className="border-border flex flex-col gap-3 border-b p-4">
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
          onClear={() => onInvoiceIdChange('')}
          label="Invoice ID"
          error={
            invalidInvoiceId ? 'Enter a complete invoice UUID.' : undefined
          }
          aria-label="Filter by invoice ID"
          placeholder="Filter by invoice UUID"
          value={invoiceId}
          onChange={(event) => onInvoiceIdChange(event.target.value)}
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
      </div>

      {hasActiveFilters ? (
        <div className="flex justify-end">
          <Button
            variant="ghost"
            leadingIcon={<RotateCcw className="h-4 w-4" aria-hidden="true" />}
            onClick={onClearFilters}
          >
            Clear filters
          </Button>
        </div>
      ) : null}
    </div>
  );
}
