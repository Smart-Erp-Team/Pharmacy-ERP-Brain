import { useState } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Pagination } from '../../../components/ui/Pagination';
import { Select } from '../../../components/ui/Select';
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
import { AiQueryStatePanel } from './AiQueryStatePanel';

const INSIGHTS_PAGE_SIZE = 10;

export interface AiInsightsListPanelProps {
  readonly branchId: string;
  readonly branchNameMap: ReadonlyMap<string, string>;
  readonly productMap: ReadonlyMap<string, Product>;
  readonly allowLookupFallback?: boolean;
  readonly productsPath?: string;
  readonly onClearBranch?: () => void;
  readonly onReviewRecommendation: (
    recommendation: BrainUpsertReorderRuleRecommendation,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

const isSeverityFilter = (value: string): value is '' | BrainInsightSeverity =>
  value === '' || value === 'high' || value === 'medium' || value === 'low';

/** Full AI alerts list with severity/branch filters and 10/page pagination. */
export function AiInsightsListPanel({
  branchId,
  branchNameMap,
  productMap,
  allowLookupFallback = true,
  productsPath,
  onClearBranch,
  onReviewRecommendation,
}: AiInsightsListPanelProps) {
  const access = useBrainAccess();
  const [severity, setSeverity] = useState<'' | BrainInsightSeverity>('');
  const [page, setPage] = useState(1);
  const insightsQuery = useBrainInsightsQuery({
    severity: severity || undefined,
    branch_id: branchId || undefined,
  });

  const allItems = insightsQuery.data?.items ?? [];
  const totalPages = Math.max(
    1,
    Math.ceil(allItems.length / INSIGHTS_PAGE_SIZE)
  );
  const safePage = Math.min(page, totalPages);
  const pageItems = allItems.slice(
    (safePage - 1) * INSIGHTS_PAGE_SIZE,
    safePage * INSIGHTS_PAGE_SIZE
  );
  const hasStaleItems = pageItems.some(
    (item) =>
      item.freshness === 'stale' ||
      item.unavailable_reasons.includes('DATA_STALE')
  );
  const errorFeedback = insightsQuery.isError
    ? formatBrainError(insightsQuery.error)
    : null;
  const hasActiveFilters =
    severity !== '' || (branchId !== '' && Boolean(onClearBranch));

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div className="w-full max-w-xs">
          <Select
            label="Alert priority"
            value={severity}
            options={BRAIN_SEVERITY_FILTER_OPTIONS}
            onChange={(event) => {
              if (isSeverityFilter(event.target.value)) {
                setSeverity(event.target.value);
                setPage(1);
              }
            }}
          />
        </div>
        {hasStaleItems ? (
          <p className="text-caption text-warning font-medium">
            Some alerts reflect older sales data and will refresh after the next
            sync.
          </p>
        ) : null}
      </div>

      <AiQueryStatePanel
        isOffline={!access.isOnline && !insightsQuery.data}
        isPending={insightsQuery.isPending}
        isFetching={insightsQuery.isFetching}
        isEmpty={allItems.length === 0}
        errorFeedback={errorFeedback}
        onRetry={() => void insightsQuery.refetch()}
        offlineTitle="AI alerts paused offline"
        offlineMessage="Reconnect to Central Office to load smart stock alerts."
        loadingLabel="Loading AI alerts"
        emptyTitle="All clear — no active AI alerts"
        emptyDescription="No stockout warnings or unusual sales spikes match the current filters."
        emptyAction={
          hasActiveFilters ? (
            <ClearFiltersButton
              onClick={() => {
                setSeverity('');
                setPage(1);
                onClearBranch?.();
              }}
            />
          ) : undefined
        }
      >
        <div className="flex flex-col gap-2.5">
          {pageItems.map((insight) => (
            <AiInsightRowCard
              key={insight.id}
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
        <Pagination
          page={safePage}
          pageSize={INSIGHTS_PAGE_SIZE}
          itemCount={allItems.length}
          hasNextPage={safePage < totalPages}
          onPageChange={setPage}
        />
      </AiQueryStatePanel>
    </div>
  );
}
