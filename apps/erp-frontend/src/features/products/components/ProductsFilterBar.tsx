import type { ClipboardEvent } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { useMemo } from 'react';
import { Search } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Input } from '../../../components/ui/Input';
import { Select } from '../../../components/ui/Select';
import { Toggle } from '../../../components/ui/Toggle';
import { useAuth } from '../../../hooks/useAuth';
import {
  extractBarcodeSearchTerm,
  parseGs1Barcode,
} from '../../../lib/barcode/gs1Parser';
import type { ProductCategory } from '../../../types/api';
import { buildProductCategoryOptions } from '../hooks/useProductsPageState';

export interface ProductsFilterBarProps {
  searchTerm: string;
  selectedCategoryId: string;
  includeInactive: boolean;
  categories: readonly ProductCategory[];
  hasActiveFilters: boolean;
  isBranchLocal?: boolean;
  onSearchChange: (value: string) => void;
  onCategoryChange: (categoryId: string) => void;
  onIncludeInactiveChange: (includeInactive: boolean) => void;
  onResetFilters: () => void;
}

export function ProductsFilterBar({
  searchTerm,
  selectedCategoryId,
  includeInactive,
  categories,
  hasActiveFilters,
  isBranchLocal,
  onSearchChange,
  onCategoryChange,
  onIncludeInactiveChange,
  onResetFilters,
}: ProductsFilterBarProps) {
  const { runtime } = useAuth();
  const showBranchLocalNotice = isBranchLocal ?? runtime === 'BranchLocal';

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
    <div className="border-border flex flex-col gap-3 border-b p-4">
      {showBranchLocalNotice ? (
        <Alert variant="info" title="Read-only catalog">
          Catalog changes require the Cloud deployment.
        </Alert>
      ) : null}

      <div className="flex flex-col gap-4 lg:flex-row lg:flex-wrap lg:items-end">
        <div className="flex-1 lg:min-w-56">
          <Input
            clearable
            data-primary-search="true"
            data-barcode-input="true"
            onClear={() => onSearchChange('')}
            label="Search products"
            placeholder="SKU, barcode, GS1 DataMatrix, or product name"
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

        <div className="flex flex-wrap items-center justify-between gap-4 lg:pb-1">
          <Toggle
            label="Include inactive"
            checked={includeInactive}
            onChange={onIncludeInactiveChange}
          />
          {hasActiveFilters ? (
            <ClearFiltersButton onClick={onResetFilters} />
          ) : null}
        </div>
      </div>
    </div>
  );
}
