import {
  useCallback,
  useEffect,
  useState,
  type FormEvent,
  type RefObject,
} from 'react';
import { Search } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Input } from '../../../../components/ui/Input';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import {
  DEFAULT_DEBOUNCE_DELAY_MS,
  useDebouncedValue,
} from '../../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { queryErrorFeedback } from '../../../../lib/api/errorFormatting';
import type { Product } from '../../../../types/api';
import { useProductsQuery } from '../../../products';
import {
  hasGs1PrefixOrControl,
  isBarcodeLikeQuery,
  usePosBarcodeLookup,
} from '../../hooks/usePosBarcodeLookup';
import type { PosScanMetadata } from '../../hooks/usePosStagingQueue';
import { CatalogProductList } from './CatalogProductList';

const PAGE_SIZE = 25;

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
  const [searchInput, setSearchInput] = useState('');
  const [page, setPage] = useState(1);

  useEffect(() => {
    searchInputRef.current?.focus();
  }, [searchInputRef]);

  const resetAndFocusSearch = useCallback(() => {
    setSearchInput('');
    setPage(1);
    searchInputRef.current?.focus();
  }, [searchInputRef]);

  const { resolveCode } = usePosBarcodeLookup({
    activeBranchId: branchId || null,
    searchInputRef,
    enabled: scannerEnabled,
    enqueueProduct: onAddProduct,
    onResetSearch: resetAndFocusSearch,
  });

  const trimmed = searchInput.trim();
  const debouncedSearch = useDebouncedValue(
    hasGs1PrefixOrControl(trimmed) ? '' : trimmed,
    DEFAULT_DEBOUNCE_DELAY_MS
  );
  const productsQuery = useProductsQuery({
    search: debouncedSearch || undefined,
    include_inactive: false,
    page,
    page_size: PAGE_SIZE,
  });
  const showSkeleton = useDelayedLoading(productsQuery.isPending);
  const isUpdating = useDelayedLoading(productsQuery.isPlaceholderData);
  const activeProducts = (productsQuery.data?.items ?? []).filter(
    (product) => product.is_active
  );
  const totalCount = productsQuery.data?.total_count ?? null;
  const hasNextPage =
    Boolean(productsQuery.data?.next_cursor) ||
    (typeof totalCount === 'number' && page * PAGE_SIZE < totalCount);
  const showPagination =
    !productsQuery.isPending &&
    !productsQuery.isError &&
    (activeProducts.length > 0 || page > 1 || hasNextPage);

  const catalogError = productsQuery.isError
    ? queryErrorFeedback(productsQuery.error, {
        fallbackTitle: 'Could not load medicines',
        fallbackMessage: 'Unable to search catalog right now.',
      })
    : null;

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (isBarcodeLikeQuery(trimmed)) {
      void resolveCode(trimmed);
    }
  };

  return (
    <Card className="flex min-w-0 flex-col gap-3 p-4">
      <CardHeader
        title="Find Medicine"
        description="Scan a barcode or type a name to add directly to the sale."
      />
      <form onSubmit={handleSubmit} className="w-full">
        <Input
          ref={searchInputRef}
          data-barcode-input="true"
          data-primary-search="true"
          aria-label="Scan barcode or search medicine"
          placeholder="Scan barcode or search medicine name / code..."
          leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
          clearable
          clearLabel="Clear search"
          onClear={resetAndFocusSearch}
          value={searchInput}
          onChange={(event) => {
            setSearchInput(event.target.value);
            setPage(1);
          }}
        />
      </form>

      {productsQuery.isPending ? (
        showSkeleton ? (
          <div role="status" aria-busy="true" className="flex flex-col gap-2">
            <Skeleton className="h-11 w-full" />
            <Skeleton className="h-11 w-full" />
            <Skeleton className="h-11 w-full" />
          </div>
        ) : (
          <div aria-busy="true" className="min-h-40" />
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
                size="sm"
                onClick={() => void productsQuery.refetch()}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : (
        <UpdatingSurface isUpdating={isUpdating}>
          <CatalogProductList
            products={activeProducts}
            selectedProductId={null}
            actionLabel="Add"
            onSelectProduct={(product) => {
              onAddProduct(product);
              resetAndFocusSearch();
            }}
          />
          {showPagination ? (
            <Pagination
              className="border-border mt-2 border-t pt-2"
              page={page}
              pageSize={PAGE_SIZE}
              itemCount={totalCount}
              hasNextPage={hasNextPage}
              isDisabled={
                productsQuery.isPlaceholderData || productsQuery.isFetching
              }
              onPageChange={setPage}
            />
          ) : null}
        </UpdatingSurface>
      )}
    </Card>
  );
}
