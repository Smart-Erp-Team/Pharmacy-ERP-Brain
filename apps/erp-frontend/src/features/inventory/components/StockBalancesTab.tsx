import { useCallback } from 'react';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Pagination } from '../../../components/ui/Pagination';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import { AiStockRiskStrip, ReorderProposalModal } from '../../ai';
import { useStockBalancesState } from '../hooks/useInventoryBranchState';
import { useStockBalancesAi } from '../hooks/useStockBalancesAi';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { StockAlertSummaryBar } from './StockAlertSummaryBar';
import { StockBalancesFilterBar } from './StockBalancesFilterBar';
import { StockBalancesTableSection } from './StockBalancesTableSection';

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
        secondaryRow={
          <StockAlertSummaryBar
            branchId={branchId}
            activeStatus={state.stockStatus}
            onSelectStatus={state.setStockStatus}
          />
        }
      />

      {ai.canReadInsights && ai.alerts.length > 0 ? (
        <div className="border-border border-b px-4 py-3">
          <AiStockRiskStrip
            insights={ai.alerts}
            productNameMap={ai.productNameMap}
            canApprove={ai.canApproveProposals}
            onReviewRecommendation={ai.openReview}
          />
        </div>
      ) : null}

      <StockBalancesTableSection
        state={state}
        ai={ai}
        productsPath={productsPath}
      />

      {!state.isLoading && !state.isError && state.showPagination ? (
        <TableCardFooter>
          <Pagination {...state.paginationProps} />
        </TableCardFooter>
      ) : null}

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
