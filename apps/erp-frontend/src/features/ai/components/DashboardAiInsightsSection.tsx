import { ArrowRight, Sparkles } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Card, CardHeader } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useDashboardAiInsights } from '../hooks/useDashboardAiInsights';
import { AiInsightRowCard } from './AiInsightRowCard';
import { ReorderProposalModal } from './ReorderProposalModal';

export interface DashboardAiInsightsSectionProps {
  readonly activeBranchId: string | null;
  readonly productsPath?: string;
  readonly auditPath?: string;
}

/**
 * Cloud-only Dashboard `Smart Stock Alerts` card. Loads in parallel with
 * `/dashboard/overview`, slices top 3 alerts, preserves height on empty state
 * (zero CLS), and never renders for Cashiers or BranchLocal.
 */
export function DashboardAiInsightsSection({
  activeBranchId,
  productsPath,
  auditPath,
}: DashboardAiInsightsSectionProps) {
  const state = useDashboardAiInsights(activeBranchId);

  if (!state.isEligible) {
    return null;
  }

  const aiAuditHref = auditPath ? `${auditPath}?tab=ai` : null;

  return (
    <>
      <Card>
        <CardHeader
          title="Smart Stock Alerts"
          description="Monitors daily sales to flag medicines at risk of running out."
          action={
            <div className="flex flex-wrap items-center gap-2">
              {state.filteredPendingCount > 0 && aiAuditHref ? (
                <Link
                  to={aiAuditHref}
                  className="focus-visible:ring-primary/40 rounded-full focus-visible:ring-2 focus-visible:outline-none"
                >
                  <Badge variant="ai" dot>
                    Pending Approvals ({state.pendingCountLabel})
                  </Badge>
                </Link>
              ) : null}
              {aiAuditHref ? (
                <Link
                  to={aiAuditHref}
                  className={buttonVariants({ variant: 'ghost', size: 'xs' })}
                >
                  View all
                  <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
                </Link>
              ) : null}
            </div>
          }
        />

        <div className="min-h-[120px] p-4">
          {!state.isOnline && !state.insightsQuery.data ? (
            <Alert variant="ai" title="Smart stock alerts paused offline">
              Reconnect to Central Office to refresh AI stock alerts.
            </Alert>
          ) : state.insightsQuery.isPending ? (
            <div
              role="status"
              aria-busy="true"
              aria-label="Loading smart stock alerts"
              className="flex flex-col gap-2.5"
            >
              <Skeleton className="h-16 w-full" />
              <Skeleton className="h-16 w-full" />
            </div>
          ) : state.errorFeedback ? (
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
          ) : state.topInsights.length === 0 ? (
            <div className="border-border bg-background/50 flex min-h-[88px] items-center justify-center gap-2 rounded-md border px-4 py-5 text-center">
              <Sparkles
                className="text-ai h-4 w-4 shrink-0"
                aria-hidden="true"
              />
              <p className="text-body-sm text-text-secondary">
                All clear — no stockout warnings or unusual demand right now.
              </p>
            </div>
          ) : (
            <div className="flex flex-col gap-2.5">
              {state.topInsights.map((insight) => (
                <AiInsightRowCard
                  key={insight.id}
                  insight={insight}
                  branchNameMap={
                    activeBranchId ? undefined : state.branchNameMap
                  }
                  productsPath={productsPath}
                  canApprove={state.canApproveProposals}
                  onReviewRecommendation={(rec, product) =>
                    state.openReview(rec, product, insight.branch_id)
                  }
                />
              ))}
            </div>
          )}
        </div>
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
