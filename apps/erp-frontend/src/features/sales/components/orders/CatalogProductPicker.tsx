import { useState, type FormEvent } from 'react';
import { Search } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { Input } from '../../../../components/ui/Input';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { useDebouncedValue } from '../../../../hooks/useDebouncedValue';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { useProductsQuery, type Product } from '../../../products';
import type { PickedCatalogLineInput } from '../../schemas/salesOrderSchema';
import { CatalogUomSelector } from './CatalogUomSelector';

export interface CatalogProductPickerProps {
  currencyCode?: string;
  onAddLine: (line: PickedCatalogLineInput) => void;
}

export function CatalogProductPicker({
  currencyCode,
  onAddLine,
}: CatalogProductPickerProps) {
  const [searchInput, setSearchInput] = useState('');
  const [flushedSearch, setFlushedSearch] = useState<string | null>(null);
  const [selectedProduct, setSelectedProduct] = useState<Product | null>(null);

  const trimmedInput = searchInput.trim();
  const debouncedSearch = useDebouncedValue(trimmedInput);
  const activeSearch =
    flushedSearch === trimmedInput ? flushedSearch : debouncedSearch;

  const productsQuery = useProductsQuery({
    search: activeSearch || undefined,
    include_inactive: false,
    page: 1,
    page_size: 20,
  });
  const isUpdating = useDelayedLoading(productsQuery.isPlaceholderData);
  const activeProducts = (productsQuery.data?.items ?? []).filter(
    (product) => product.is_active
  );
  const handleSearchSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setFlushedSearch(trimmedInput);
  };

  return (
    <div className="flex flex-col gap-3">
      <form
        onSubmit={handleSearchSubmit}
        className="flex flex-wrap items-end gap-2"
      >
        <div className="min-w-[240px] flex-1">
          <Input
            label="Search catalog"
            placeholder="Search by product name, SKU, or barcode..."
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={searchInput}
            onChange={(event) => {
              const nextValue = event.target.value;
              setSearchInput(nextValue);
              if (flushedSearch !== null && nextValue.trim() !== flushedSearch)
                setFlushedSearch(null);
            }}
          />
        </div>
        <Button type="submit" variant="secondary">
          Search
        </Button>
      </form>

      {productsQuery.isPending ? (
        <div className="flex flex-col gap-2" aria-label="Loading catalog">
          <Skeleton className="h-9 w-full" />
          <Skeleton className="h-9 w-full" />
        </div>
      ) : productsQuery.isError ? (
        <Alert variant="danger" title="Catalog search failed">
          <div className="flex items-center gap-2">
            <span>Unable to load active catalog products.</span>
            <Button
              variant="secondary"
              onClick={() => void productsQuery.refetch()}
            >
              Retry
            </Button>
          </div>
        </Alert>
      ) : (
        <UpdatingSurface isUpdating={isUpdating}>
          {activeProducts.length === 0 ? (
            <EmptyState
              title="No active products found"
              description="Try a different product name, SKU, or barcode."
            />
          ) : (
            <ul
              aria-label="Catalog products"
              className="border-border divide-border max-h-52 divide-y overflow-y-auto rounded-md border"
            >
              {activeProducts.map((product) => {
                const isSelected =
                  selectedProduct?.product_id === product.product_id;
                return (
                  <li
                    key={product.product_id}
                    className={`flex items-center justify-between gap-3 px-3 py-2 ${isSelected ? 'bg-primary-soft' : 'bg-surface'}`}
                  >
                    <div className="flex flex-col">
                      <span className="text-body text-text font-semibold">
                        {product.name}
                      </span>
                      <span className="text-caption text-text-muted">
                        SKU: {product.sku}
                        {product.barcode
                          ? ` · Barcode: ${product.barcode}`
                          : ''}
                      </span>
                    </div>
                    <Button
                      variant={isSelected ? 'primary' : 'secondary'}
                      onClick={() => setSelectedProduct(product)}
                    >
                      {isSelected ? 'Selected' : 'Select'}
                    </Button>
                  </li>
                );
              })}
            </ul>
          )}
        </UpdatingSurface>
      )}

      {selectedProduct ? (
        <CatalogUomSelector
          key={selectedProduct.product_id}
          product={selectedProduct}
          currencyCode={currencyCode}
          onAddLine={(line) => {
            onAddLine(line);
            setSelectedProduct(null);
          }}
          onCancelSelection={() => setSelectedProduct(null)}
        />
      ) : null}
    </div>
  );
}
