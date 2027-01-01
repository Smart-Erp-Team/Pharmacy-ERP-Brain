import { useRef } from 'react';
import { Search } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Input } from '../../../../components/ui/Input';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { queryErrorFeedback } from '../../../../lib/api/errorFormatting';
import { useCatalogPickerController } from '../../hooks/useCatalogPickerController';
import type { PickedCatalogLineInput } from '../../schemas/salesOrderSchema';
import { CatalogProductList } from './CatalogProductList';
import { PosStagingQueue } from './PosStagingQueue';

export interface CatalogProductPickerProps {
  branchId?: string;
  currencyCode?: string;
  scannerEnabled?: boolean;
  onAddLine: (line: PickedCatalogLineInput) => void;
}

export function CatalogProductPicker({
  branchId,
  currencyCode,
  scannerEnabled = true,
  onAddLine,
}: CatalogProductPickerProps) {
  const searchInputRef = useRef<HTMLInputElement | null>(null);
  const picker = useCatalogPickerController(searchInputRef, scannerEnabled);
  const showPagination =
    !picker.productsQuery.isPending &&
    !picker.productsQuery.isError &&
    (picker.activeProducts.length > 0 || picker.page > 1 || picker.hasNextPage);
  const catalogError = picker.productsQuery.isError
    ? queryErrorFeedback(picker.productsQuery.error, {
        fallbackTitle: 'Catalog search failed',
        fallbackMessage: 'Unable to load active catalog products.',
      })
    : null;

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
            placeholder="Search by product name, code, or scan barcode..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            clearable
            clearLabel="Clear search"
            data-primary-search="true"
            onClear={picker.resetAndFocusSearch}
            value={picker.searchInput}
            onChange={(event) => picker.handleSearchChange(event.target.value)}
          />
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
      ) : catalogError ? (
        <Alert
          variant="danger"
          title={catalogError.title}
          supportRef={catalogError.supportRef}
        >
          <div className="flex items-center gap-2">
            <span>{catalogError.message}</span>
            {catalogError.isRetryable ? (
              <Button
                variant="secondary"
                onClick={() => void picker.productsQuery.refetch()}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : (
        <UpdatingSurface isUpdating={picker.isUpdating}>
          <CatalogProductList
            products={picker.activeProducts}
            selectedProductId={null}
            onSelectProduct={picker.handleSelectProduct}
          />
          {showPagination ? (
            <Pagination
              className="border-border mt-2 border-t pt-2"
              page={picker.page}
              pageSize={picker.pageSize}
              itemCount={picker.totalCount}
              hasNextPage={picker.hasNextPage}
              isDisabled={
                picker.productsQuery.isPlaceholderData ||
                picker.productsQuery.isFetching
              }
              onPageChange={picker.onPageChange}
            />
          ) : null}
        </UpdatingSurface>
      )}

      <PosStagingQueue
        items={picker.queue.items}
        branchId={branchId}
        currencyCode={currencyCode}
        actions={picker.queue.actions}
        onAddLine={onAddLine}
        onAfterCommit={picker.focusSearch}
      />
    </div>
  );
}
