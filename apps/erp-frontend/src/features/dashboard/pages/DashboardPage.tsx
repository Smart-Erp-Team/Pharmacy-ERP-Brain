import { Badge } from '../../../components/ui/Badge';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { DashboardAiInsightsSection } from '../../ai';
import { DashboardLoadingSkeleton } from '../components/DashboardLoadingSkeleton';
import { DashboardNeedsAttentionStrip } from '../components/DashboardNeedsAttentionStrip';
import { DashboardQuickActions } from '../components/DashboardQuickActions';
import { DashboardSalesSection } from '../components/DashboardSalesSection';
import { TrialQuickStartCard } from '../components/TrialQuickStartCard';
import { formatBusinessDateLabel } from '../components/dashboardFormatters';
import { useDashboardPageState } from '../hooks/useDashboardPageState';

export interface DashboardPageProps {
  readonly inventoryPath: string;
  readonly salesOrdersPath: string;
  readonly salesReturnsPath: string;
  readonly salesInvoicesPath: string;
  readonly productsPath: string;
  readonly employeesPath: string;
  readonly auditPath?: string;
  readonly aiPath?: string;
}

/**
 * Calm Executive Dashboard Overview with 4 crisp SaaS KPI cards, conditional
 * Needs Attention bar, parallel Cloud-only Smart Stock Alerts, and Admin
 * quick-start checklist.
 */
export function DashboardPage({
  inventoryPath,
  salesOrdersPath,
  salesReturnsPath,
  salesInvoicesPath,
  productsPath,
  employeesPath,
  auditPath,
  aiPath,
}: DashboardPageProps) {
  const state = useDashboardPageState(aiPath);
  const { overviewQuery, overview } = state;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        title="Home"
        description="Today's sales, stock alerts, and items that need your attention."
        status={
          <div className="flex min-h-6 flex-wrap items-center gap-2">
            {overview ? (
              <>
                <span title={state.scopeTitle}>
                  <Badge variant="info" dot>
                    {state.scopeLabel}
                  </Badge>
                </span>
                <Badge variant="neutral">
                  {formatBusinessDateLabel(overview.as_of_business_date)}
                </Badge>
              </>
            ) : null}
          </div>
        }
        actions={
          <DashboardQuickActions
            runtime={state.effectiveRuntime}
            isAdmin={state.isAdmin}
            canReadSales={state.canReadSales}
            canReadInventory={state.canReadInventory}
            canWriteInventory={state.canWriteInventory}
            salesOrdersPath={salesOrdersPath}
            inventoryPath={inventoryPath}
            productsPath={productsPath}
            isRefreshing={overviewQuery.isFetching && !overviewQuery.isPending}
            isPending={overviewQuery.isPending}
            onRefresh={() => void overviewQuery.refetch()}
          />
        }
      />

      {overviewQuery.isPending ? (
        state.showInitialSkeleton ? (
          <DashboardLoadingSkeleton />
        ) : (
          <div aria-busy="true" className="min-h-[280px]" />
        )
      ) : overviewQuery.isError ? (
        <ErrorAlert
          title="Could not load workspace overview"
          error={queryErrorFeedback(overviewQuery.error, {
            fallbackTitle: 'Could not load workspace overview',
            fallbackMessage: 'Unable to load dashboard overview KPIs.',
          })}
          isRetrying={overviewQuery.isFetching}
          onRetry={() => void overviewQuery.refetch()}
        />
      ) : overview ? (
        <UpdatingSurface
          isUpdating={state.isBackgroundUpdating}
          className="flex flex-col gap-5"
        >
          {state.showTrialChecklist ? (
            <TrialQuickStartCard
              overview={overview}
              runtime={state.effectiveRuntime}
              productsPath={productsPath}
              inventoryPath={inventoryPath}
              salesOrdersPath={salesOrdersPath}
              employeesPath={employeesPath}
              onDismiss={state.handleDismissChecklist}
            />
          ) : null}

          <DashboardSalesSection
            overview={overview}
            salesInvoicesPath={salesInvoicesPath}
            inventoryPath={inventoryPath}
            canReadSales={state.canReadSales}
            canReadInventory={state.canReadInventory}
            isCashier={state.isCashier}
          />

          <DashboardNeedsAttentionStrip
            overview={overview}
            salesReturnsPath={salesReturnsPath}
            canReadSales={state.canReadSales}
            auditPath={auditPath}
            canViewSync={state.canViewSync}
            aiPath={state.showAiInsights ? aiPath : undefined}
            pendingAiApprovalsCount={state.pendingAiApprovalsCount}
            pendingAiApprovalsLabel={state.pendingAiApprovalsLabel}
          />
        </UpdatingSurface>
      ) : null}

      {state.showAiInsights ? (
        <DashboardAiInsightsSection
          activeBranchId={state.activeBranchId}
          productsPath={productsPath}
          aiPath={aiPath}
          auditPath={auditPath}
        />
      ) : null}
    </div>
  );
}
