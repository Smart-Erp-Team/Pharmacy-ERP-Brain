import type { ClipboardEvent } from 'react';
import { useMemo } from 'react';
import { Search } from 'lucide-react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import {
  StatusFilterControl,
  type EntityStatusFilter,
} from '../../../components/ui/StatusFilterControl';
import {
  extractBarcodeSearchTerm,
  parseGs1Barcode,
} from '../../../lib/barcode/gs1Parser';
import type { ProductCategory } from '../../../types/api';
import { buildProductCategoryOptions } from '../hooks/useProductsPageState';

export interface ProductsFilterBarProps {
  searchTerm: string;
  selectedCategoryId: string;
  statusFilter: EntityStatusFilter;
  categories: readonly ProductCategory[];
  hasActiveFilters: boolean;
  isBranchLocal?: boolean;
  onSearchChange: (value: string) => void;
  onCategoryChange: (categoryId: string) => void;
  onStatusFilterChange: (status: EntityStatusFilter) => void;
  onResetFilters: () => void;
}

export function ProductsFilterBar({
  searchTerm,
  selectedCategoryId,
  statusFilter,
  categories,
  hasActiveFilters,
  onSearchChange,
  onCategoryChange,
  onStatusFilterChange,
  onResetFilters,
}: ProductsFilterBarProps) {
  const includeInactive = statusFilter !== 'active';
  const categoryOptions = useMemo(
    () =>
      buildProductCategoryOptions(categories, {
        includeInactive,
        emptyLabel: 'All categories',
        currentCategoryId: selectedCategoryId || undefined,
      }),
    [categories, includeInactive, selectedCategoryId]
  );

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
    <div className="border-border bg-background/40 border-b px-5 py-3.5">
      <div className="flex flex-col gap-4 lg:flex-row lg:flex-wrap lg:items-end">
        <div className="flex-1 lg:min-w-56">
          <Input
            clearable
            data-primary-search="true"
            data-barcode-input="true"
            onClear={() => onSearchChange('')}
            label="Search products"
            placeholder="Search product name, code, or barcode..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchTerm}
            onChange={(event) => onSearchChange(event.target.value)}
            onPaste={handleSearchPaste}
          />
        </div>

        <div className="lg:w-52 2xl:w-60">
          <Select
            label="Category"
            options={categoryOptions}
            value={selectedCategoryId}
            onChange={(event) => onCategoryChange(event.target.value)}
          />
        </div>

        <div className="flex flex-wrap items-end gap-3">
          <StatusFilterControl
            value={statusFilter}
            onChange={onStatusFilterChange}
            ariaLabel="Product status filter"
          />
          {hasActiveFilters ? (
            <ClearFiltersButton onClick={onResetFilters} />
          ) : null}
        </div>
      </div>
    </div>
  );
}
