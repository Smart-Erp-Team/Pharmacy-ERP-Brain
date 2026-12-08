import { useRef } from 'react';
import { Search, X } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useCatalogPickerController } from '../../hooks/usePosStagingQueue';
import type { PickedCatalogLineInput } from '../../schemas/salesOrderSchema';
import { CatalogProductList } from './CatalogProductList';
import { PosStagingQueue } from './PosStagingQueue';

export interface CatalogProductPickerProps {
  currencyCode?: string;
  onAddLine: (line: PickedCatalogLineInput) => void;
}

export function CatalogProductPicker({
  currencyCode,
  onAddLine,
}: CatalogProductPickerProps) {
  const searchInputRef = useRef<HTMLInputElement | null>(null);
  const picker = useCatalogPickerController(searchInputRef);

  return (
    <div className="flex flex-col gap-3">
      <form
        onSubmit={picker.handleSearchSubmit}
        className="flex flex-wrap items-end gap-2"
      >
        <div className="relative min-w-[240px] flex-1">
          <Input
            ref={searchInputRef}
            data-barcode-input="true"
            label="Search catalog"
            placeholder="Search by product name, SKU, or scan GS1 barcode..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            className={picker.searchInput.length > 0 ? 'pr-9' : ''}
            value={picker.searchInput}
            onChange={(event) => picker.handleSearchChange(event.target.value)}
          />
          {picker.searchInput.length > 0 ? (
            <Button
              type="button"
              variant="ghost"
              aria-label="Clear search"
              onClick={picker.resetAndFocusSearch}
              className="absolute right-1 bottom-0.5 !min-h-8 !px-2"
            >
              <X className="h-4 w-4" aria-hidden="true" />
            </Button>
          ) : null}
        </div>
        <Button
          type="submit"
          variant="secondary"
          isLoading={picker.isResolving}
        >
          Search
        </Button>
      </form>

      {picker.productsQuery.isPending ? (
        picker.showSkeleton ? (
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading catalog"
            className="flex flex-col gap-2"
          >
            <Skeleton className="h-9 w-full" />
            <Skeleton className="h-9 w-full" />
          </div>
        ) : (
          <div aria-busy="true" className="min-h-24" />
        )
      ) : picker.productsQuery.isError ? (
        <Alert variant="danger" title="Catalog search failed">
          <div className="flex items-center gap-2">
            <span>Unable to load active catalog products.</span>
            <Button
              variant="secondary"
              onClick={() => void picker.productsQuery.refetch()}
            >
              Retry
            </Button>
          </div>
        </Alert>
      ) : (
        <UpdatingSurface isUpdating={picker.isUpdating}>
          <CatalogProductList
            products={picker.activeProducts}
            selectedProductId={null}
            onSelectProduct={picker.handleSelectProduct}
          />
        </UpdatingSurface>
      )}

      <PosStagingQueue
        items={picker.queue.items}
        currencyCode={currencyCode}
        actions={picker.queue.actions}
        onAddLine={onAddLine}
        onAfterCommit={picker.focusSearch}
      />
    </div>
  );
}
