import type { ClipboardEvent, ReactNode } from 'react';
import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { TableToolbar } from '../../../components/ui/TableToolbar';
import {
  extractBarcodeSearchTerm,
  parseGs1Barcode,
} from '../../../lib/barcode/gs1Parser';
import type { InventoryStockStatusFilter } from '../../../types/api';
import { BALANCE_STOCK_STATUS_OPTIONS } from '../hooks/useInventoryBranchState';

export interface StockBalancesFilterBarProps {
  search: string;
  onSearchChange: (value: string) => void;
  stockStatus: InventoryStockStatusFilter | '';
  onStockStatusChange: (value: string) => void;
  locationId: string;
  locationOptions: readonly SelectOption[];
  onLocationChange: (value: string) => void;
  hasFilters: boolean;
  onClearFilters: () => void;
  secondaryRow?: ReactNode;
}

export function StockBalancesFilterBar({
  search,
  onSearchChange,
  stockStatus,
  onStockStatusChange,
  locationId,
  locationOptions,
  onLocationChange,
  hasFilters,
  onClearFilters,
  secondaryRow,
}: StockBalancesFilterBarProps) {
  const handleSearchPaste = (event: ClipboardEvent<HTMLInputElement>) => {
    const pasted = event.clipboardData.getData('text');
    const parsed = parseGs1Barcode(pasted);
    if (!parsed.isGs1 && parsed.gtin14 === null) {
      return;
    }
    const extracted = extractBarcodeSearchTerm(pasted);
    if (extracted && extracted !== pasted.trim()) {
      event.preventDefault();
      onSearchChange(extracted);
    }
  };

  return (
    <TableToolbar
      className="rounded-none"
      search={
        <Input
          clearable
          data-primary-search="true"
          data-barcode-input="true"
          onClear={() => onSearchChange('')}
          aria-label="Search medicines"
          placeholder="Search medicine name, ingredient, barcode, or batch..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={search}
          onChange={(e) => onSearchChange(e.target.value)}
          onPaste={handleSearchPaste}
        />
      }
      filters={
        <>
          <div className="w-44 shrink-0">
            <Select
              aria-label="Status"
              options={BALANCE_STOCK_STATUS_OPTIONS}
              value={stockStatus}
              onChange={(e) => onStockStatusChange(e.target.value)}
            />
          </div>
          <div className="w-48 shrink-0">
            <Select
              aria-label="Storage location"
              options={locationOptions}
              value={locationId}
              onChange={(e) => onLocationChange(e.target.value)}
            />
          </div>
          {hasFilters ? <ClearFiltersButton onClick={onClearFilters} /> : null}
        </>
      }
      secondaryRow={secondaryRow}
    />
  );
}
