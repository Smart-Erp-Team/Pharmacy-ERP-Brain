import { Sparkles } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useDashboardAiInsights } from '../hooks/useDashboardAiInsights';
import { AiInsightRowCard } from './AiInsightRowCard';
import { DashboardAiHeader } from './DashboardAiHeader';
import { ReorderProposalModal } from './ReorderProposalModal';

export interface DashboardAiInsightsSectionProps {
  readonly activeBranchId: string | null;
  readonly productsPath?: string;
  readonly aiPath?: string;
  readonly auditPath?: string;
}

/**
 * Cloud-only Dashboard `Smart Stock Alerts` card with restrained `--color-ai`
 * left accent bar, CLS-safe height, and 1-click navigation to `/ai`.
 */
export function DashboardAiInsightsSection({
  activeBranchId,
  productsPath,
  aiPath,
  auditPath,
}: DashboardAiInsightsSectionProps) {
  const state = useDashboardAiInsights(activeBranchId);

  if (!state.isEligible) {
    return null;
  }

  const aiHubHref = aiPath ?? (auditPath ? `${auditPath}?tab=ai` : null);
  const approvalsHref = aiPath
    ? `${aiPath}?tab=approvals`
    : auditPath
      ? `${auditPath}?tab=ai`
      : null;

  return (
    <>
      <Card className="border-l-ai overflow-hidden border-l-[3px]">
        <DashboardAiHeader
          filteredPendingCount={state.filteredPendingCount}
          pendingCountLabel={state.pendingCountLabel}
          approvalsHref={approvalsHref}
          aiHubHref={aiHubHref}
        />

        {!state.isOnline && !state.insightsQuery.data ? (
          <div className="min-h-[120px] p-5">
            <Alert variant="ai" title="Smart stock alerts paused offline">
              Reconnect to Central Office to refresh AI stock alerts.
            </Alert>
          </div>
        ) : state.insightsQuery.isPending ? (
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading smart stock alerts"
            className="flex min-h-[120px] flex-col gap-2.5 p-5"
          >
            <Skeleton className="h-16 w-full" />
            <Skeleton className="h-16 w-full" />
          </div>
        ) : state.errorFeedback ? (
          <div className="min-h-[120px] p-5">
            <Alert
              variant="ai"
              title={state.errorFeedback.title}
              supportRef={state.errorFeedback.supportRef}
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span>{state.errorFeedback.message}</span>
                {state.errorFeedback.isRetryable ? (
                  <Button
                    variant="secondary"
                    size="xs"
                    isLoading={state.insightsQuery.isFetching}
                    onClick={() => void state.insightsQuery.refetch()}
                  >
                    Retry
                  </Button>
                ) : null}
              </div>
            </Alert>
          </div>
        ) : state.topInsights.length === 0 ? (
          <div className="flex min-h-[120px] items-center justify-center p-5">
            <div className="border-border bg-background/50 flex w-full items-center justify-center gap-2 rounded-md border px-4 py-5 text-center">
              <Sparkles
                className="text-ai h-4 w-4 shrink-0"
                aria-hidden="true"
              />
              <p className="text-body-sm text-text-secondary">
                All clear — no stockout warnings or unusual demand right now.
              </p>
            </div>
          </div>
        ) : (
          <div className="divide-border min-h-[120px] divide-y">
            {state.topInsights.map((insight) => (
              <AiInsightRowCard
                key={insight.id}
                flush
                insight={insight}
                branchNameMap={activeBranchId ? undefined : state.branchNameMap}
                productsPath={productsPath}
                canApprove={state.canApproveProposals}
                onReviewRecommendation={(rec, product) =>
                  state.openReview(rec, product, insight.branch_id)
                }
              />
            ))}
          </div>
        )}
      </Card>

      <ReorderProposalModal
        open={state.reviewTarget !== null}
        onClose={state.closeReview}
        recommendation={state.reviewTarget?.recommendation}
        product={state.reviewTarget?.product}
        branchLabel={state.reviewTarget?.branchLabel}
        productsPath={productsPath}
      />
    </>
  );
}
