import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import type { useStockBalancesAi } from '../hooks/useStockBalancesAi';
import type { useStockBalancesState } from '../hooks/useInventoryBranchState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { StockBalanceProductRow } from './StockBalanceProductRow';

export interface StockBalancesTableSectionProps {
  readonly state: ReturnType<typeof useStockBalancesState>;
  readonly ai: ReturnType<typeof useStockBalancesAi>;
  readonly productsPath?: string;
}

export function StockBalancesTableSection({
  state,
  ai,
  productsPath,
}: StockBalancesTableSectionProps) {
  return (
    <>
      {state.hasLookupError ? (
        <div className="px-4 pt-3">
          <Alert
            variant="warning"
            supportRef={state.lookupSupportRef}
            title={
              state.lookupErrorFeedback?.title ??
              'Some lookup details are unavailable'
            }
          >
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>Balances are available. {state.lookupErrorMessage}</span>
              {state.lookupErrorFeedback?.isRetryable !== false ? (
                <Button
                  variant="secondary"
                  size="sm"
                  isLoading={state.isRetryingLookups}
                  onClick={state.retry}
                >
                  Retry
                </Button>
              ) : null}
            </div>
          </Alert>
        </div>
      ) : null}

      {state.isLoading ? (
        <InventoryTabLoadingState
          showSkeleton={state.showInitialSkeleton}
          label="Loading stock balances"
          className="p-4"
        />
      ) : state.isError ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load stock balances"
            error={state.errorFeedback}
            isRetrying={state.isRetrying}
            onRetry={state.retry}
          />
        </div>
      ) : (
        <UpdatingSurface isUpdating={state.isUpdating}>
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
                  <TableHead>Medicine</TableHead>
                  <TableHead numeric>On-hand</TableHead>
                  <TableHead numeric>Available</TableHead>
                  <TableHead numeric>Avg cost</TableHead>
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
                    aiInsight={ai.insightsByProductId.get(productId)}
                    canApproveAi={ai.canApproveProposals}
                    productsPath={productsPath}
                    onReviewAiRecommendation={ai.openReview}
                  />
                ))}
              </TableBody>
            </Table>
          )}
        </UpdatingSurface>
      )}
    </>
  );
}
