import type { RefObject } from 'react';
import { Search } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Input } from '../../../../components/ui/Input';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import type { Product } from '../../../../types/api';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import {
  QUICK_POS_CATALOG_PAGE_SIZE,
  useQuickPosCatalog,
} from '../../hooks/useQuickPosCatalog';
import { PosKeyHint } from '../PosKeyHint';
import { CatalogProductList } from './CatalogProductList';

export interface QuickPosCatalogPaneProps {
  branchId: string;
  scannerEnabled: boolean;
  searchInputRef: RefObject<HTMLInputElement | null>;
  onAddProduct: (
    product: Product,
    scanMetadata?: PosScanMetadata | null
  ) => boolean | 'pending' | void;
}

export function QuickPosCatalogPane({
  branchId,
  scannerEnabled,
  searchInputRef,
  onAddProduct,
}: QuickPosCatalogPaneProps) {
  const catalog = useQuickPosCatalog(
    branchId,
    scannerEnabled,
    searchInputRef,
    onAddProduct
  );

  return (
    <Card className="min-w-0">
      <CardHeader
        title="Find Medicine"
        description="Scan a barcode or type a name to add directly to the sale."
        action={
          <span className="text-caption text-text-muted hidden items-center gap-1.5 sm:inline-flex">
            <PosKeyHint ariaHidden>Enter</PosKeyHint>
            <span>to add</span>
          </span>
        }
      />
      <div className="flex flex-col gap-3 p-4">
        <form onSubmit={catalog.handleSubmit} className="w-full">
          <Input
            ref={searchInputRef}
            data-barcode-input="true"
            data-primary-search="true"
            aria-label="Scan barcode or search medicine"
            placeholder="Scan barcode or search medicine name / code..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            clearable
            clearLabel="Clear search"
            onClear={catalog.resetAndFocusSearch}
            value={catalog.searchInput}
            onChange={(event) => {
              catalog.setSearchInput(event.target.value);
              catalog.setPage(1);
            }}
          />
        </form>

        {catalog.productsQuery.isPending ? (
          catalog.showSkeleton ? (
            <div
              role="status"
              aria-busy="true"
              aria-label="Loading medicines"
              className="flex flex-col gap-2"
            >
              <Skeleton className="h-11 w-full" />
              <Skeleton className="h-11 w-full" />
              <Skeleton className="h-11 w-full" />
            </div>
          ) : (
            <div aria-busy="true" className="min-h-40" />
          )
        ) : catalog.catalogError ? (
          <Alert
            variant="danger"
            title={catalog.catalogError.title}
            supportRef={catalog.catalogError.supportRef}
          >
            <div className="flex items-center gap-2">
              <span>{catalog.catalogError.message}</span>
              {catalog.catalogError.isRetryable ? (
                <Button
                  variant="secondary"
                  size="sm"
                  onClick={() => void catalog.productsQuery.refetch()}
                >
                  Retry
                </Button>
              ) : null}
            </div>
          </Alert>
        ) : (
          <UpdatingSurface isUpdating={catalog.isUpdating}>
            <CatalogProductList
              products={catalog.activeProducts}
              selectedProductId={null}
              actionLabel="Add"
              onSelectProduct={(product) => {
                onAddProduct(product);
                catalog.resetAndFocusSearch();
              }}
            />
          </UpdatingSurface>
        )}
      </div>
      {!catalog.productsQuery.isPending &&
      !catalog.catalogError &&
      catalog.showPagination ? (
        <TableCardFooter>
          <Pagination
            page={catalog.page}
            pageSize={QUICK_POS_CATALOG_PAGE_SIZE}
            itemCount={catalog.totalCount}
            hasNextPage={catalog.hasNextPage}
            isDisabled={
              catalog.productsQuery.isPlaceholderData ||
              catalog.productsQuery.isFetching
            }
            onPageChange={catalog.setPage}
          />
        </TableCardFooter>
      ) : null}
    </Card>
  );
}
