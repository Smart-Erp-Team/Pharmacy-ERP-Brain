import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { Pagination } from '../../../components/ui/Pagination';
import { Skeleton } from '../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import type { Product } from '../../../types/api';
import { ProductTableRow } from './ProductTableRow';
import { ProductsTableEmptyState } from './ProductsTableEmptyState';

export interface ProductsTableProps {
  products: readonly Product[];
  categoryNameById: ReadonlyMap<string, string>;
  getCategoryName?: (categoryId: string) => string;
  canWriteCatalog: boolean;
  isLoading: boolean;
  isUpdating?: boolean;
  isPaginationDisabled?: boolean;
  errorMessage: string | null;
  errorFeedback?: ErrorFeedback | null;
  isRetrying?: boolean;
  supportRef?: string;
  togglingProductIds: readonly string[];
  hasActiveFilters: boolean;
  page: number;
  pageSize: number;
  totalCount: number | null;
  hasNextPage: boolean;
  onPageChange: (page: number) => void;
  onRetry: () => void;
  onResetFilters: () => void;
  onAddProduct: () => void;
  onViewProduct: (product: Product) => void;
  onEditProduct: (product: Product) => void;
  onToggleActive: (product: Product, nextActive: boolean) => void;
}

const COLUMNS = [
  { label: 'Product', numeric: false, skeleton: 'h-4 w-40' },
  { label: 'SKU / Barcode', numeric: false, skeleton: 'h-4 w-28' },
  { label: 'Category', numeric: false, skeleton: 'h-4 w-24' },
  { label: 'Tax', numeric: true, skeleton: 'ml-auto h-4 w-12' },
  { label: 'Base Unit', numeric: false, skeleton: 'h-4 w-16' },
  { label: 'Sale Price', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Status', numeric: false, skeleton: 'h-5 w-20' },
  { label: 'Actions', numeric: true, skeleton: 'h-8 w-32' },
] as const;

function renderHeaders(columns: readonly (typeof COLUMNS)[number][]) {
  return (
    <TableHeader>
      <TableRow>
        {columns.map((c) => (
          <TableHead key={c.label} numeric={c.numeric}>
            {c.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );
}

export function ProductsTable(p: ProductsTableProps) {
  const showInitialSkeleton = useDelayedLoading(p.isLoading);
  const visibleColumns = p.canWriteCatalog
    ? COLUMNS
    : COLUMNS.filter((c) => c.label !== 'Actions');
  const headers = renderHeaders(visibleColumns);
  const resolvedError =
    p.errorFeedback ??
    (p.errorMessage
      ? { message: p.errorMessage, supportRef: p.supportRef }
      : null);
  if (resolvedError) {
    return (
      <div className="p-6">
        <ErrorAlert
          title="Could not load products"
          error={resolvedError}
          isRetrying={p.isRetrying}
          onRetry={p.onRetry}
        />
      </div>
    );
  }
  if (p.isLoading) {
    return showInitialSkeleton ? (
      <div role="status" aria-busy="true" aria-label="Loading products">
        <Table className="min-w-[840px]">
          {headers}
          <TableBody>
            {[0, 1, 2, 3].map((row) => (
              <TableRow key={row}>
                {visibleColumns.map((c) => (
                  <TableCell key={c.label} numeric={c.numeric}>
                    <Skeleton className={c.skeleton} />
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
    ) : (
      <div aria-busy="true" className="min-h-40" />
    );
  }
  return (
    <>
      <UpdatingSurface isUpdating={p.isUpdating ?? false}>
        {p.products.length === 0 ? (
          <ProductsTableEmptyState
            hasActiveFilters={p.hasActiveFilters}
            canWriteCatalog={p.canWriteCatalog}
            onResetFilters={p.onResetFilters}
            onAddProduct={p.onAddProduct}
          />
        ) : (
          <Table className="min-w-[840px]">
            {headers}
            <TableBody>
              {p.products.map((product) => (
                <ProductTableRow
                  key={product.product_id}
                  product={product}
                  categoryName={
                    p.getCategoryName?.(product.category_id) ??
                    p.categoryNameById.get(product.category_id) ??
                    'Category unavailable'
                  }
                  canWriteCatalog={p.canWriteCatalog}
                  isToggling={p.togglingProductIds.includes(product.product_id)}
                  onView={p.onViewProduct}
                  onEdit={p.onEditProduct}
                  onToggleActive={p.onToggleActive}
                />
              ))}
            </TableBody>
          </Table>
        )}
      </UpdatingSurface>
      {p.products.length > 0 || p.page > 1 || p.hasNextPage ? (
        <Pagination
          className="border-border border-t px-4 py-3"
          page={p.page}
          pageSize={p.pageSize}
          itemCount={p.totalCount}
          hasNextPage={p.hasNextPage}
          isDisabled={p.isPaginationDisabled}
          onPageChange={p.onPageChange}
        />
      ) : null}
    </>
  );
}
