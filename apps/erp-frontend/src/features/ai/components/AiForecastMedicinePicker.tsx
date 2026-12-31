import { Search } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Input } from '../../../components/ui/Input';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Product } from '../../../types/api';

export interface AiForecastMedicinePickerProps {
  readonly branchOptions: readonly SelectOption[];
  readonly branchId: string;
  readonly onBranchChange: (branchId: string) => void;
  readonly searchTerm: string;
  readonly onSearchChange: (value: string) => void;
  readonly products: readonly Product[];
  readonly selectedProductId: string | null;
  readonly isLoading: boolean;
  readonly isError: boolean;
  readonly error: unknown;
  readonly isFetching: boolean;
  readonly onRetry: () => void;
  readonly onSelectProduct: (product: Product) => void;
}

/** Interactive branch + searchable medicine selector for the Demand Forecasts tab. */
export function AiForecastMedicinePicker({
  branchOptions,
  branchId,
  onBranchChange,
  searchTerm,
  onSearchChange,
  products,
  selectedProductId,
  isLoading,
  isError,
  error,
  isFetching,
  onRetry,
  onSelectProduct,
}: AiForecastMedicinePickerProps) {
  return (
    <div className="flex flex-col gap-3.5">
      <div className="grid grid-cols-1 gap-3 md:grid-cols-[minmax(220px,280px)_minmax(0,1fr)]">
        <Select
          label="Forecast branch"
          options={branchOptions}
          value={branchId}
          onChange={(event) => onBranchChange(event.target.value)}
        />
        <Input
          clearable
          data-primary-search="true"
          onClear={() => onSearchChange('')}
          label="Find medicine"
          placeholder="Search medicine name, code, or barcode..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          value={searchTerm}
          onChange={(event) => onSearchChange(event.target.value)}
        />
      </div>

      {isError ? (
        <ErrorAlert
          title="Could not load medicines"
          error={queryErrorFeedback(error, {
            fallbackTitle: 'Could not load medicines',
            fallbackMessage: 'Unable to search medicines for demand forecast.',
          })}
          isRetrying={isFetching}
          onRetry={onRetry}
        />
      ) : isLoading ? (
        <div
          role="status"
          aria-busy="true"
          aria-label="Loading medicines"
          className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3"
        >
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
        </div>
      ) : products.length === 0 ? (
        <p className="text-body-sm text-text-secondary border-border bg-background/50 rounded-md border px-4 py-3">
          {searchTerm.trim()
            ? `No active medicines match "${searchTerm.trim()}".`
            : 'No active medicines found in the catalog.'}
        </p>
      ) : (
        <div
          role="listbox"
          aria-label="Select medicine for forecast"
          className="grid max-h-48 grid-cols-1 gap-2 overflow-y-auto pr-1 sm:grid-cols-2 lg:grid-cols-3"
        >
          {products.map((product) => {
            const isSelected = product.product_id === selectedProductId;
            return (
              <button
                key={product.product_id}
                type="button"
                role="option"
                aria-selected={isSelected}
                onClick={() => onSelectProduct(product)}
                className={`focus-visible:ring-primary/30 flex cursor-pointer items-center justify-between gap-2.5 rounded-md border px-3.5 py-2.5 text-left transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none ${
                  isSelected
                    ? 'border-ai bg-ai-soft/40 text-text shadow-xs'
                    : 'border-border bg-surface text-text hover:border-border-strong hover:bg-background/60'
                }`}
              >
                <div className="min-w-0">
                  <div
                    className="text-body-sm truncate font-semibold"
                    title={product.name}
                  >
                    {product.name}
                  </div>
                  <div
                    className="text-caption text-text-muted truncate font-mono tabular-nums"
                    title={product.sku}
                  >
                    {product.sku}
                  </div>
                </div>
                <Badge variant={isSelected ? 'ai' : 'neutral'}>
                  {product.base_uom_code}
                </Badge>
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
