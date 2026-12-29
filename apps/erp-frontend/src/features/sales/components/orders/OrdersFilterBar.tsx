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
    ? 'Showing matches from the latest 200 orders. Narrow the dates to see older orders.'
    : isSearchPending
      ? 'Searching...'
      : undefined;
  const gridColsClass = showBranchFilter
    ? 'lg:grid-cols-[minmax(160px,1.05fr)_minmax(190px,1.35fr)_minmax(135px,0.9fr)_minmax(135px,0.9fr)_minmax(150px,0.95fr)]'
    : 'lg:grid-cols-[minmax(200px,1.4fr)_minmax(145px,0.9fr)_minmax(145px,0.9fr)_minmax(160px,1fr)]';

  return (
    <div className="border-border bg-background/40 flex flex-col gap-3 border-b px-5 py-3.5">
      <div
        className={`grid grid-cols-1 items-end gap-3 md:grid-cols-2 ${gridColsClass}`}
      >
        {showBranchFilter ? (
          <div className="min-w-0">
            <Select
              label="Branch"
              value={branchId}
              options={branchOptions}
              onChange={(event) => onBranchChange(event.target.value)}
            />
          </div>
        ) : null}

        {onSearchChange ? (
          <div className="min-w-0">
            <Input
              clearable
              data-primary-search="true"
              onClear={() => onSearchChange('')}
              label="Search orders"
              placeholder="Search by order number..."
              leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
              value={searchTerm}
              onChange={(event) => onSearchChange(event.target.value)}
            />
          </div>
        ) : null}

        <div className="min-w-0">
          <Input type="date" label="From date" {...dates.from} />
        </div>

        <div className="min-w-0">
          <Input type="date" label="To date" {...dates.to} />
        </div>

        <div className="min-w-0">
          <Select
            label="Status"
            value={status}
            options={ORDER_STATUS_FILTER_OPTIONS}
            onChange={(event) =>
              onStatusChange(parseOrderStatusFilter(event.target.value))
            }
          />
        </div>
      </div>

      {searchHint || hasActiveFilters ? (
        <div className="flex flex-wrap items-center justify-between gap-2">
          {searchHint ? (
            <p className="text-body-sm text-text-muted">{searchHint}</p>
          ) : (
            <span />
          )}
          {hasActiveFilters ? (
            <ClearFiltersButton onClick={onClearFilters} />
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
