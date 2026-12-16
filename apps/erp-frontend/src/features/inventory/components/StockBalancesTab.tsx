import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Pagination } from '../../../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useStockBalancesState } from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { StockBalanceProductRow } from './StockBalanceProductRow';
import { StockBalancesFilterBar } from './StockBalancesFilterBar';

export interface StockBalancesTabProps {
  branchId: string;
}

export function StockBalancesTab({ branchId }: StockBalancesTabProps) {
  const state = useStockBalancesState(branchId);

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
            Balances are available. Location choices may be incomplete.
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
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <Alert
              variant="danger"
              supportRef={state.supportRef}
              title="Could not load stock balances"
            >
              Unable to retrieve balances for this branch.
            </Alert>
            <Button variant="secondary" onClick={state.retry}>
              Retry
            </Button>
          </div>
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
