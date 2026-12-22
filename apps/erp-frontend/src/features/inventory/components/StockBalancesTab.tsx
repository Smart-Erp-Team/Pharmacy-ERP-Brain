import { useCallback } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Pagination } from '../../../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import { useStockBalancesState } from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { StockBalanceProductRow } from './StockBalanceProductRow';
import { StockBalancesFilterBar } from './StockBalancesFilterBar';

export interface StockBalancesTabProps {
  branchId: string;
  isBranchesLoading?: boolean;
}

export function StockBalancesTab({
  branchId,
  isBranchesLoading = false,
}: StockBalancesTabProps) {
  const state = useStockBalancesState(branchId);
  const handleBarcodeScan = useCallback(
    (code: string) => {
      state.setSearch(extractBarcodeSearchTerm(code) || code.trim());
    },
    [state]
  );

  useBarcodeScanner({
    enabled: !isBranchesLoading && Boolean(branchId.trim()),
    onScan: handleBarcodeScan,
  });

  if (isBranchesLoading) {
    return (
      <Card>
        <CardHeader title="Stock Balances & FEFO Batches" />
        <div className="p-4">
          <InventoryTabLoadingState showSkeleton label="Loading branches" />
        </div>
      </Card>
    );
  }
  if (!branchId.trim()) {
    return (
      <Card>
        <CardHeader title="Stock Balances & FEFO Batches" />
        <EmptyState
          title="Select a branch"
          description="Choose an accessible branch to inspect stock balances and FEFO batches."
        />
      </Card>
    );
  }

  return (
    <Card>
      <CardHeader
        title="Stock Balances & FEFO Batches"
        description="Read-only projection grouped by product. Expand a row to inspect batches sorted by earliest expiry (FEFO), with NON-LOT last."
      />
      <div className="flex flex-col gap-4 p-4">
        <StockBalancesFilterBar
          search={state.search}
          onSearchChange={state.setSearch}
          stockStatus={state.stockStatus}
          onStockStatusChange={state.setStockStatus}
          locationId={state.locationId}
          locationOptions={state.locationOptions}
          onLocationChange={state.setLocationId}
          hasFilters={state.hasFilters}
          onClearFilters={state.clearFilters}
        />

        {state.hasLookupError ? (
          <Alert
            variant="warning"
            supportRef={state.lookupSupportRef}
            title="Some lookup details are unavailable"
          >
            Balances are available. {state.lookupErrorMessage}{' '}
            <Button variant="secondary" onClick={state.retry}>
              Retry lookups
            </Button>
          </Alert>
        ) : null}
        {state.isLoading ? (
          <InventoryTabLoadingState
            showSkeleton={state.showInitialSkeleton}
            label="Loading stock balances"
          />
        ) : state.isError ? (
          <ErrorAlert
            title="Could not load stock balances"
            error={
              state.errorMessage
                ? { message: state.errorMessage, supportRef: state.supportRef }
                : null
            }
            onRetry={state.retry}
          />
        ) : (
          <UpdatingSurface
            isUpdating={state.isUpdating}
            className="flex flex-col gap-4"
          >
            {state.groupedProducts.length === 0 ? (
              <EmptyState
                title="No matching stock balances"
                description={
                  state.hasFilters
                    ? 'Try adjusting or clearing your search and filter criteria.'
                    : 'No stock balances are recorded in this branch yet.'
                }
                action={
                  state.hasFilters ? (
                    <Button variant="secondary" onClick={state.clearFilters}>
                      Clear filters
                    </Button>
                  ) : undefined
                }
              />
            ) : (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Product</TableHead>
                    <TableHead numeric>On-hand (shown rows)</TableHead>
                    <TableHead numeric>Available (shown rows)</TableHead>
                    <TableHead numeric>Avg cost (shown rows)</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {state.groupedProducts.map(([productId, group]) => (
                    <StockBalanceProductRow
                      key={productId}
                      productId={productId}
                      items={group.items}
                      stockStatus={state.stockStatus}
                      expanded={state.expandedIds.includes(productId)}
                      onToggleExpand={() => state.toggleExpand(productId)}
                    />
                  ))}
                </TableBody>
              </Table>
            )}
            {state.showPagination ? (
              <Pagination {...state.paginationProps} />
            ) : null}
          </UpdatingSurface>
        )}
      </div>
    </Card>
  );
}
