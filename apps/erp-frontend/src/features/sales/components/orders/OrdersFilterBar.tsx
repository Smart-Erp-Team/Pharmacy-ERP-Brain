import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../../components/ui/ClearFiltersButton';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import { TableToolbar } from '../../../../components/ui/TableToolbar';
import {
  ORDER_STATUS_FILTER_OPTIONS,
  parseOrderStatusFilter,
  type OrderStatusFilter,
} from '../../schemas/salesOrderSchema';
import { SalesDateRangeInputs } from '../SalesDateRangeInputs';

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
  const searchHint = searchWindowLimited
    ? 'Showing matches from the latest 200 orders. Narrow the dates to see older orders.'
    : isSearchPending
      ? 'Searching...'
      : undefined;

  return (
    <TableToolbar
      className="rounded-t-none"
      search={
        onSearchChange ? (
          <Input
            clearable
            data-primary-search="true"
            onClear={() => onSearchChange('')}
            aria-label="Search orders"
            placeholder="Search by order number..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
          />
        ) : undefined
      }
      filters={
        <>
          {showBranchFilter ? (
            <div className="min-w-[160px]">
              <Select
                aria-label="Branch"
                value={branchId}
                options={branchOptions}
                onChange={(event) => onBranchChange(event.target.value)}
              />
            </div>
          ) : null}
          <div className="min-w-[148px]">
            <Select
              aria-label="Status"
              value={status}
              options={ORDER_STATUS_FILTER_OPTIONS}
              onChange={(event) =>
                onStatusChange(parseOrderStatusFilter(event.target.value))
              }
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
        searchHint ? (
          <p className="text-caption text-text-muted">{searchHint}</p>
        ) : undefined
      }
    />
  );
}
