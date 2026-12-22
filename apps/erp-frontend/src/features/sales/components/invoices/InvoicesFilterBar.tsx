import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { historyDateFields } from '../../../../lib/dateUtils';
import { Search } from 'lucide-react';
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
              options={branchOptions}
              value={branchId}
              onChange={(event) => onBranchChange(event.target.value)}
            />
          </div>
        ) : null}
        <div className="min-w-0">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onInvoiceNoChange('')}
            label="Invoice number"
            maxLength={40}
            placeholder="Search by invoice number..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={invoiceNo}
            onChange={(event) => onInvoiceNoChange(event.target.value)}
          />
        </div>
        <div className="min-w-0">
          <Input label="From date (UTC)" type="date" {...dates.from} />
        </div>
        <div className="min-w-0">
          <Input label="To date (UTC)" type="date" {...dates.to} />
        </div>
        <div className="min-w-0">
          <Select
            label="Payment status"
            options={PAYMENT_STATUS_OPTIONS}
            value={paymentStatus}
            onChange={(event) => onPaymentStatusChange(event.target.value)}
          />
        </div>
      </div>
      {hasActiveFilters ? (
        <div className="flex justify-end">
          <ClearFiltersButton onClick={onClearFilters} />
        </div>
      ) : null}
    </div>
  );
}
