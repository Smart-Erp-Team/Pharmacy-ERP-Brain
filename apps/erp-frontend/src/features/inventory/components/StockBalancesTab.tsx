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
import { AiStockRiskStrip, ReorderProposalModal } from '../../ai';
import { useStockBalancesState } from '../hooks/useInventoryBranchState';
import { useStockBalancesAi } from '../hooks/useStockBalancesAi';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { StockAlertSummaryBar } from './StockAlertSummaryBar';
import { StockBalanceProductRow } from './StockBalanceProductRow';
import { StockBalancesFilterBar } from './StockBalancesFilterBar';

export interface StockBalancesTabProps {
  branchId: string;
  branchName?: string;
  isBranchesLoading?: boolean;
  productsPath?: string;
}

export function StockBalancesTab({
  branchId,
  branchName,
  isBranchesLoading = false,
  productsPath,
}: StockBalancesTabProps) {
  const state = useStockBalancesState(branchId);
  const ai = useStockBalancesAi(branchId, state.groupedProducts);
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
        <CardHeader title="Stock & Batches" />
        <div className="p-4">
          <InventoryTabLoadingState showSkeleton label="Loading branches" />
        </div>
      </Card>
    );
  }
  if (!branchId.trim()) {
    return (
      <Card>
        <CardHeader title="Stock & Batches" />
        <EmptyState
          title="Select a branch"
          description="Choose an accessible branch to check stock quantities and batches."
        />
      </Card>
    );
  }

  return (
    <Card>
      <CardHeader
        title="Stock & Batches"
        description="Grouped by medicine. Expand any row to see batches ordered earliest expiry first."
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

        <StockAlertSummaryBar
          branchId={branchId}
          activeStatus={state.stockStatus}
          onSelectStatus={state.setStockStatus}
        />

        {ai.canReadInsights ? (
          <AiStockRiskStrip
            insights={ai.alerts}
            productNameMap={ai.productNameMap}
            canApprove={ai.canApproveProposals}
            onReviewRecommendation={ai.openReview}
          />
        ) : null}

        {state.hasLookupError ? (
          <Alert
            variant="warning"
            supportRef={state.lookupSupportRef}
            title={
              state.lookupErrorFeedback?.title ??
              'Some lookup details are unavailable'
            }
          >
            Balances are available. {state.lookupErrorMessage}{' '}
            {state.lookupErrorFeedback?.isRetryable !== false ? (
              <Button
                variant="secondary"
                isLoading={state.isRetryingLookups}
                onClick={state.retry}
              >
                Retry
              </Button>
            ) : null}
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
            error={state.errorFeedback}
            isRetrying={state.isRetrying}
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
            {state.showPagination ? (
              <Pagination {...state.paginationProps} />
            ) : null}
          </UpdatingSurface>
        )}
      </div>
      <ReorderProposalModal
        open={ai.reviewRecommendation !== null}
        onClose={ai.closeReview}
        recommendation={ai.reviewRecommendation}
        branchLabel={branchName}
        productsPath={productsPath}
      />
    </Card>
  );
}
