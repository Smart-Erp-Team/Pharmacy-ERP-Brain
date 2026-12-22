import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { historyDateFields } from '../../../../lib/dateUtils';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import {
  ORDER_STATUS_FILTER_OPTIONS,
  parseOrderStatusFilter,
  type OrderStatusFilter,
} from '../../schemas/salesOrderSchema';

export interface OrdersFilterBarProps {
  showBranchFilter: boolean;
  branchOptions: readonly SelectOption[];
  branchId: string;
  onBranchChange: (branchId: string) => void;
  searchTerm?: string;
  onSearchChange?: (value: string) => void;
  isSearchPending?: boolean;
  searchWindowLimited?: boolean;
  status: OrderStatusFilter;
  onStatusChange: (status: OrderStatusFilter) => void;
  fromDate: string;
  onFromDateChange: (value: string) => void;
  toDate: string;
  onToDateChange: (value: string) => void;
  hasActiveFilters: boolean;
  onClearFilters: () => void;
}

export function OrdersFilterBar({
  showBranchFilter,
  branchOptions,
  branchId,
  onBranchChange,
  searchTerm = '',
  onSearchChange,
  isSearchPending = false,
  searchWindowLimited = false,
  status,
  onStatusChange,
  fromDate,
  onFromDateChange,
  toDate,
  onToDateChange,
  hasActiveFilters,
  onClearFilters,
}: OrdersFilterBarProps) {
  const dates = historyDateFields(
    fromDate,
    toDate,
    onFromDateChange,
    onToDateChange
  );
  const searchHint = searchWindowLimited
    ? 'Matching within the latest 200 orders. Narrow the dates for older orders.'
    : isSearchPending
      ? 'Searching...'
      : undefined;
  return (
    <div className="border-border bg-background/40 flex flex-wrap items-end gap-3 border-b px-5 py-3.5">
      {onSearchChange ? (
        <div className="min-w-[220px] flex-1">
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onSearchChange('')}
            label="Search order #"
            placeholder="Search order # (e.g. SO-2026-...)"
            hint={searchHint}
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
          />
        </div>
      ) : null}

      {showBranchFilter ? (
        <div className="min-w-[200px] flex-1">
          <Select
            label="Branch"
            value={branchId}
            options={branchOptions}
            onChange={(event) => onBranchChange(event.target.value)}
          />
        </div>
      ) : null}

      <div className="w-44 shrink-0">
        <Select
          label="Status"
          value={status}
          options={ORDER_STATUS_FILTER_OPTIONS}
          onChange={(event) =>
            onStatusChange(parseOrderStatusFilter(event.target.value))
          }
        />
      </div>

      <div className="min-w-[155px]">
        <Input type="date" label="From date (UTC)" {...dates.from} />
      </div>

      <div className="min-w-[155px]">
        <Input type="date" label="To date (UTC)" {...dates.to} />
      </div>

      {hasActiveFilters ? (
        <ClearFiltersButton onClick={onClearFilters} />
      ) : null}
    </div>
  );
}
