import { historyDateFields } from '../../../../lib/dateUtils';
import { Search, X } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import { PAYMENT_STATUSES } from '../../../../lib/api/salesNormalizers';
import { formatPaymentStatusLabel } from './invoiceFormatters';
import { SalesDatePresetBar } from './SalesDatePresetBar';
import type { SalesDatePresetId } from './salesDatePresets';

const PAYMENT_STATUS_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'All payment statuses' },
  ...PAYMENT_STATUSES.map((status) => ({
    value: status,
    label: formatPaymentStatusLabel(status),
  })),
];

export interface InvoicesFilterBarProps {
  invoiceNo: string;
  branchId: string;
  paymentStatus: string;
  fromDate: string;
  toDate: string;
  activeDatePreset: SalesDatePresetId;
  showBranchFilter: boolean;
  branchOptions: readonly SelectOption[];
  hasActiveFilters: boolean;
  onInvoiceNoChange: (value: string) => void;
  onBranchChange: (value: string) => void;
  onPaymentStatusChange: (value: string) => void;
  onFromDateChange: (value: string) => void;
  onToDateChange: (value: string) => void;
  onDatePresetSelect: (preset: SalesDatePresetId) => void;
  onClearFilters: () => void;
}

export function InvoicesFilterBar({
  invoiceNo,
  branchId,
  paymentStatus,
  fromDate,
  toDate,
  activeDatePreset,
  showBranchFilter,
  branchOptions,
  hasActiveFilters,
  onInvoiceNoChange,
  onBranchChange,
  onPaymentStatusChange,
  onFromDateChange,
  onToDateChange,
  onDatePresetSelect,
  onClearFilters,
}: InvoicesFilterBarProps) {
  const dates = historyDateFields(
    fromDate,
    toDate,
    onFromDateChange,
    onToDateChange
  );
  return (
    <div className="border-border flex flex-col gap-4 border-b p-4">
      <SalesDatePresetBar
        activePreset={activeDatePreset}
        onSelectPreset={onDatePresetSelect}
      />
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-5">
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onInvoiceNoChange('')}
          label="Invoice number"
          maxLength={40}
          placeholder="Search invoice no..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={invoiceNo}
          onChange={(event) => onInvoiceNoChange(event.target.value)}
        />
        {showBranchFilter ? (
          <Select
            label="Branch"
            options={branchOptions}
            value={branchId}
            onChange={(event) => onBranchChange(event.target.value)}
          />
        ) : null}
        <Select
          label="Payment status"
          options={PAYMENT_STATUS_OPTIONS}
          value={paymentStatus}
          onChange={(event) => onPaymentStatusChange(event.target.value)}
        />
        <Input label="From date (UTC)" type="date" {...dates.from} />
        <Input label="To date (UTC)" type="date" {...dates.to} />
      </div>
      <div className="flex justify-end">
        <Button
          variant="secondary"
          disabled={!hasActiveFilters}
          leadingIcon={<X className="h-4 w-4" aria-hidden="true" />}
          onClick={onClearFilters}
        >
          Clear filters
        </Button>
      </div>
    </div>
  );
}
