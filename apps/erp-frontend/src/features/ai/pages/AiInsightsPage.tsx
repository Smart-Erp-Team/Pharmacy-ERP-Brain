import { lazy, Suspense } from 'react';
import { Card } from '../../../components/ui/Card';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Skeleton } from '../../../components/ui/Skeleton';
import { Tabs } from '../../../components/ui/Tabs';
import { AiBranchSelect } from '../components/AiBranchSelect';
import { AiInsightsListPanel } from '../components/AiInsightsListPanel';
import { AiPageStatusBadges } from '../components/AiPageStatusBadges';
import { AiProposalsReviewPanel } from '../components/AiProposalsReviewPanel';
import { AiSummaryMetricsStrip } from '../components/AiSummaryMetricsStrip';
import { AiSystemHealthCard } from '../components/AiSystemHealthCard';
import { ReorderProposalModal } from '../components/ReorderProposalModal';
import { AI_TAB_LABELS, useAiInsightsPage } from '../hooks/useAiInsightsPage';

const AiDemandForecastExplorer = lazy(() =>
  import('../components/AiDemandForecastExplorer').then((m) => ({
    default: m.AiDemandForecastExplorer,
  }))
);

const TAB_LABELS: readonly string[] = [
  AI_TAB_LABELS.alerts,
  AI_TAB_LABELS.approvals,
  AI_TAB_LABELS.forecasts,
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
  const branchFilter =
    state.allowedBranches.length > 0 ? (
      <AiBranchSelect
        value={state.effectiveBranchId}
        options={state.branchOptions}
        onChange={state.setSelectedBranchId}
      />
    ) : undefined;

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        title="AI Insights"
        description="Smart stockout alerts, human-reviewed reorder rule approvals, and interactive medicine demand forecasts."
        status={
          <AiPageStatusBadges
            pendingCount={state.pendingCount}
            pendingCountLabel={state.pendingCountLabel}
          />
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

      <AiSummaryMetricsStrip
        branchId={state.effectiveBranchId}
        branchNameMap={state.branchNameMap}
        branchCount={state.allowedBranches.length}
        pendingCount={state.pendingCount}
        pendingCountLabel={state.pendingCountLabel}
        activeTab={state.activeTab}
        onSelectTab={state.setActiveTab}
      />

      <Tabs
        variant="underline"
        labels={TAB_LABELS}
        activeLabel={AI_TAB_LABELS[state.activeTab]}
        onChange={state.handleTabLabelChange}
      />

      <Card className="overflow-hidden">
        {state.activeTab === 'alerts' ? (
          <AiInsightsListPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            productsPath={productsPath}
            branchFilter={branchFilter}
            onClearBranch={clearBranch}
            onReviewRecommendation={state.openRecommendationModal}
          />
        ) : state.activeTab === 'approvals' ? (
          <AiProposalsReviewPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            branchFilter={branchFilter}
            onClearBranch={clearBranch}
            onInspectProposal={state.openProposalModal}
          />
        ) : (
          <div className="p-5">
            <Suspense
              fallback={
                <div
                  role="status"
                  aria-busy="true"
                  aria-label="Loading demand forecast explorer"
                  className="flex flex-col gap-3"
                >
                  <Skeleton className="h-10 w-full" />
                  <Skeleton className="h-72 w-full" />
                </div>
              }
            >
              <AiDemandForecastExplorer
                branches={state.allowedBranches}
                initialBranchId={state.effectiveBranchId || undefined}
                productsPath={productsPath}
              />
            </Suspense>
          </div>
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
