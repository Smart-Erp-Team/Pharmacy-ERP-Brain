import { lazy, Suspense } from 'react';
import { Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { Tabs } from '../../../components/ui/Tabs';
import { AiInsightsListPanel } from '../components/AiInsightsListPanel';
import { AiProposalsReviewPanel } from '../components/AiProposalsReviewPanel';
import { AiSystemHealthCard } from '../components/AiSystemHealthCard';
import { ReorderProposalModal } from '../components/ReorderProposalModal';
import {
  AI_TAB_LABELS,
  useAiInsightsPage,
  type AiInsightsTabId,
} from '../hooks/useAiInsightsPage';

const AiDemandForecastExplorer = lazy(() =>
  import('../components/AiDemandForecastExplorer').then((module) => ({
    default: module.AiDemandForecastExplorer,
  }))
);

const TAB_ORDER: readonly AiInsightsTabId[] = [
  'alerts',
  'approvals',
  'forecasts',
];

export interface AiInsightsPageProps {
  readonly productsPath?: string;
}

/** Cloud-only `/ai` hub: Smart Alerts, Pending Approvals, Demand Forecasts, Job Health. */
export function AiInsightsPage({ productsPath }: AiInsightsPageProps = {}) {
  const state = useAiInsightsPage();
  const clearBranch = state.effectiveBranchId
    ? () => state.setSelectedBranchId('')
    : undefined;

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        eyebrow="Central Office"
        title="AI Insights"
        description="Smart stockout alerts, human-reviewed reorder rule approvals, and interactive medicine demand forecasts."
        status={
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="ai">
              <Sparkles className="h-3 w-3" aria-hidden="true" />
              Central Office AI
            </Badge>
            {state.pendingCount > 0 ? (
              <Badge variant="warning" dot>
                {state.pendingCountLabel} pending{' '}
                {state.pendingCount === 1 ? 'approval' : 'approvals'}
              </Badge>
            ) : null}
          </div>
        }
      />

      {state.branchesError ? (
        <ErrorAlert
          title={state.branchesError.title}
          error={state.branchesError}
          isRetrying={state.branchesQuery.isFetching}
          onRetry={
            state.branchesError.isRetryable
              ? () => void state.branchesQuery.refetch()
              : undefined
          }
        />
      ) : null}

      <div className="flex flex-wrap items-end justify-between gap-3">
        <Tabs
          labels={TAB_ORDER.map((id) => AI_TAB_LABELS[id])}
          activeLabel={AI_TAB_LABELS[state.activeTab]}
          onChange={state.handleTabLabelChange}
        />
        {state.activeTab !== 'forecasts' && state.allowedBranches.length > 0 ? (
          <div className="w-full max-w-xs">
            <Select
              label="Branch"
              value={state.effectiveBranchId}
              options={state.branchOptions}
              onChange={(event) =>
                state.setSelectedBranchId(event.target.value)
              }
            />
          </div>
        ) : null}
      </div>

      <Card className="p-5">
        {state.activeTab === 'alerts' ? (
          <AiInsightsListPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            productsPath={productsPath}
            onClearBranch={clearBranch}
            onReviewRecommendation={state.openRecommendationModal}
          />
        ) : state.activeTab === 'approvals' ? (
          <AiProposalsReviewPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            onClearBranch={clearBranch}
            onInspectProposal={state.openProposalModal}
          />
        ) : (
          <Suspense
            fallback={
              <div
                role="status"
                aria-busy="true"
                aria-label="Loading demand forecast explorer"
                className="flex flex-col gap-3"
              >
                <Skeleton className="h-10 w-full" />
                <Skeleton className="h-64 w-full" />
              </div>
            }
          >
            <AiDemandForecastExplorer
              branches={state.allowedBranches}
              initialBranchId={state.effectiveBranchId || undefined}
              productsPath={productsPath}
            />
          </Suspense>
        )}
      </Card>

      <AiSystemHealthCard />

      <ReorderProposalModal
        open={state.modalTarget !== null}
        onClose={state.closeModal}
        proposal={state.modalTarget?.proposal}
        recommendation={state.modalTarget?.recommendation}
        product={state.modalTarget?.product}
        branchLabel={state.modalTarget?.branchLabel}
        productsPath={productsPath}
      />
    </div>
  );
}
