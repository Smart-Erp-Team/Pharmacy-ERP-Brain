import { X } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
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
  status,
  onStatusChange,
  fromDate,
  onFromDateChange,
  toDate,
  onToDateChange,
  hasActiveFilters,
  onClearFilters,
}: OrdersFilterBarProps) {
  return (
    <div className="border-border flex flex-wrap items-end gap-3 border-b px-4 py-3">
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

      <div className="min-w-[160px] flex-1">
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
        <Input
          type="date"
          label="From date (UTC)"
          value={fromDate}
          onChange={(event) => onFromDateChange(event.target.value)}
        />
      </div>

      <div className="min-w-[155px]">
        <Input
          type="date"
          label="To date (UTC)"
          value={toDate}
          onChange={(event) => onToDateChange(event.target.value)}
        />
      </div>

      {hasActiveFilters ? (
        <Button
          variant="ghost"
          leadingIcon={<X className="h-4 w-4" aria-hidden="true" />}
          onClick={onClearFilters}
        >
          Clear filters
        </Button>
      ) : null}
    </div>
  );
}
