import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import { TableToolbar } from '../../../../components/ui/TableToolbar';
import { PAYMENT_STATUSES } from '../../../../lib/api/salesNormalizers';
import { SalesDateRangeInputs } from '../SalesDateRangeInputs';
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
  return (
    <TableToolbar
      search={
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onInvoiceNoChange('')}
          aria-label="Invoice number"
          maxLength={40}
          placeholder="Search by invoice number..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={invoiceNo}
          onChange={(event) => onInvoiceNoChange(event.target.value)}
        />
      }
      filters={
        <>
          {showBranchFilter ? (
            <div className="min-w-[160px]">
              <Select
                aria-label="Branch"
                options={branchOptions}
                value={branchId}
                onChange={(event) => onBranchChange(event.target.value)}
              />
            </div>
          ) : null}
          <div className="min-w-[168px]">
            <Select
              aria-label="Payment status"
              options={PAYMENT_STATUS_OPTIONS}
              value={paymentStatus}
              onChange={(event) => onPaymentStatusChange(event.target.value)}
            />
          </div>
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
