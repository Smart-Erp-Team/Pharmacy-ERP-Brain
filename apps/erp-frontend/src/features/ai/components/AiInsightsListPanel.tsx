import { useState, type ReactNode } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Pagination } from '../../../components/ui/Pagination';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import type {
  BrainInsightSeverity,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import {
  useBrainAccess,
  useBrainInsightsQuery,
} from '../../../lib/api/useBrain';
import { BRAIN_SEVERITY_FILTER_OPTIONS } from '../../../lib/formatters/brainLabels';
import type { Product } from '../../../types/api';
import { AiInsightRowCard } from './AiInsightRowCard';
import { AiListToolbar } from './AiListToolbar';
import { AiQueryStatePanel } from './AiQueryStatePanel';

const PAGE_SIZE = 10;

export interface AiInsightsListPanelProps {
  readonly branchId: string;
  readonly branchNameMap: ReadonlyMap<string, string>;
  readonly productMap: ReadonlyMap<string, Product>;
  readonly allowLookupFallback?: boolean;
  readonly productsPath?: string;
  readonly toolbarStart?: ReactNode;
  readonly branchFilter?: ReactNode;
  readonly onClearBranch?: () => void;
  readonly onReviewRecommendation: (
    recommendation: BrainUpsertReorderRuleRecommendation,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

const isSeverity = (v: string): v is '' | BrainInsightSeverity =>
  v === '' || v === 'high' || v === 'medium' || v === 'low';

/** Full AI alerts list inside a cohesive SaaS Data Card with toolbar & footer. */
export function AiInsightsListPanel({
  branchId,
  branchNameMap,
  productMap,
  allowLookupFallback = true,
  productsPath,
  toolbarStart,
  branchFilter,
  onClearBranch,
  onReviewRecommendation,
}: AiInsightsListPanelProps) {
  const access = useBrainAccess();
  const [severity, setSeverity] = useState<'' | BrainInsightSeverity>('');
  const [page, setPage] = useState(1);
  const query = useBrainInsightsQuery({
    severity: severity || undefined,
    branch_id: branchId || undefined,
  });

  const allItems = query.data?.items ?? [];
  const totalPages = Math.max(1, Math.ceil(allItems.length / PAGE_SIZE));
  const safePage = Math.min(page, totalPages);
  const pageItems = allItems.slice(
    (safePage - 1) * PAGE_SIZE,
    safePage * PAGE_SIZE
  );
  const hasStale = pageItems.some(
    (i) =>
      i.freshness === 'stale' || i.unavailable_reasons.includes('DATA_STALE')
  );
  const hasFilters =
    severity !== '' || (branchId !== '' && Boolean(onClearBranch));
  const handleClear = () => {
    setSeverity('');
    setPage(1);
    onClearBranch?.();
  };

  return (
    <div className="flex flex-col">
      <AiListToolbar
        filterLabel="Alert priority"
        filterValue={severity}
        filterOptions={BRAIN_SEVERITY_FILTER_OPTIONS}
        toolbarStart={toolbarStart}
        branchFilter={branchFilter}
        onFilterChange={(v) => {
          if (isSeverity(v)) {
            setSeverity(v);
            setPage(1);
          }
        }}
        secondaryNote={
          hasStale ? (
            <p className="text-caption text-warning font-medium">
              Some alerts reflect older sales data and will refresh after the
              next sync.
            </p>
          ) : undefined
        }
      />

      <AiQueryStatePanel
        padded
        isOffline={!access.isOnline && !query.data}
        isPending={query.isPending}
        isFetching={query.isFetching}
        isEmpty={allItems.length === 0}
        errorFeedback={query.isError ? formatBrainError(query.error) : null}
        onRetry={() => void query.refetch()}
        offlineTitle="AI alerts paused offline"
        offlineMessage="Reconnect to Central Office to load smart stock alerts."
        loadingLabel="Loading AI alerts"
        emptyTitle="All clear — no active AI alerts"
        emptyDescription="No stockout warnings or unusual sales spikes match the current filters."
        emptyAction={
          hasFilters ? <ClearFiltersButton onClick={handleClear} /> : undefined
        }
      >
        <div className="divide-border divide-y">
          {pageItems.map((insight) => (
            <AiInsightRowCard
              key={insight.id}
              flush
              insight={insight}
              knownProduct={productMap.get(insight.entity_id)}
              allowLookupFallback={allowLookupFallback}
              branchNameMap={branchNameMap}
              productsPath={productsPath}
              canApprove={access.canApproveProposals}
              onReviewRecommendation={onReviewRecommendation}
            />
          ))}
        </div>
        <TableCardFooter>
          <Pagination
            page={safePage}
            pageSize={PAGE_SIZE}
            itemCount={allItems.length}
            hasNextPage={safePage < totalPages}
            onPageChange={setPage}
          />
        </TableCardFooter>
      </AiQueryStatePanel>
    </div>
  );
}
