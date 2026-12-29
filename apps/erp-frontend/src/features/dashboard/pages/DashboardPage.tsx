import { useState } from 'react';
import { Badge } from '../../../components/ui/Badge';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { useLocalNodeStatusQuery } from '../../../lib/api/useLocalNode';
import { useBrainProposalsQuery } from '../../../lib/api/useBrain';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import {
  canReadBrainInsights,
  canRetrySync,
} from '../../../lib/auth/permissions';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { DashboardAiInsightsSection } from '../../ai';
import { useBranchesQuery } from '../../branches';
import { DashboardLoadingSkeleton } from '../components/DashboardLoadingSkeleton';
import { DashboardNeedsAttentionStrip } from '../components/DashboardNeedsAttentionStrip';
import { DashboardQuickActions } from '../components/DashboardQuickActions';
import { DashboardSalesSection } from '../components/DashboardSalesSection';
import { TrialQuickStartCard } from '../components/TrialQuickStartCard';
import { formatBusinessDateLabel } from '../components/dashboardFormatters';
import { useDashboardOverviewQuery } from '../hooks/useDashboardOverview';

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
 * Calm Workspace Dashboard Overview with 4 hero cards, conditional Needs
 * Attention strip, parallel Cloud-only AI Smart Stock Alerts, and per-org
 * Admin quick-start checklist.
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
  const { activeBranchId, runtime, can, hasRole, currentUser, activeNode } =
    useAuth();
  const capabilitiesQuery = useCapabilitiesQuery();
  const overviewQuery = useDashboardOverviewQuery(activeBranchId);
  const branchesQuery = useBranchesQuery(
    { page: 1, page_size: 100, include_inactive: true },
    { enabled: runtime === 'Cloud' && Boolean(overviewQuery.data?.branch_id) }
  );
  const localNodeStatus = useLocalNodeStatusQuery({
    enabled: activeNode === 'branchLocal',
  });

  const orgId = currentUser?.organization_id ?? null;
  const [dismissedForOrg, setDismissedForOrg] = useState<string | null>(null);
  const isChecklistDismissed =
    (orgId !== null && dismissedForOrg === orgId) ||
    tokenStorage.isTrialChecklistDismissed(orgId);

  const showInitialSkeleton = useDelayedLoading(overviewQuery.isPending);
  const isBackgroundUpdating = useDelayedLoading(
    overviewQuery.isPlaceholderData ||
      (!overviewQuery.isPending && overviewQuery.isFetching)
  );

  const isAdmin = hasRole('Admin');
  const isCashier =
    hasRole('Cashier') && !hasRole('Admin') && !hasRole('Pharmacist');
  const canReadInventory = can('inventory:read');
  const canWriteInventory = can('inventory:write');
  const canReadSales =
    can('sales:read') && (capabilitiesQuery.data?.stage ?? 0) >= 2;

  const overview = overviewQuery.data;
  const effectiveRuntime = overview?.runtime_mode ?? runtime;
  const showAiInsights =
    activeNode === 'cloud' &&
    canReadBrainInsights(effectiveRuntime, currentUser);
  const canViewSync = canRetrySync(effectiveRuntime, currentUser);
  const pendingProposalsQuery = useBrainProposalsQuery(
    { status: 'pending', limit: 200 },
    { enabled: showAiInsights && Boolean(aiPath) }
  );
  const rawPendingProposals = pendingProposalsQuery.data?.items ?? [];
  const pendingAiApprovalsCount = activeBranchId
    ? rawPendingProposals.filter(
        (proposal) =>
          proposal.tool_name === 'upsert_reorder_rule' &&
          proposal.arguments.branch_id === activeBranchId
      ).length
    : rawPendingProposals.length;
  const pendingAiApprovalsLabel =
    rawPendingProposals.length >= 200 && pendingAiApprovalsCount > 0
      ? `${pendingAiApprovalsCount}+`
      : String(pendingAiApprovalsCount);
  const resolvedBranch = overview?.branch_id
    ? branchesQuery.data?.items.find((b) => b.branch_id === overview.branch_id)
    : undefined;
  const fallbackBranch = formatFallbackEntityLabel(
    'branch',
    overview?.branch_id
  );
  const scopeLabel = !overview?.branch_id
    ? 'All Branches'
    : resolvedBranch
      ? formatBranchLabel(resolvedBranch)
      : localNodeStatus.data?.branch_id === overview.branch_id
        ? formatBranchLabel({
            branch_code: localNodeStatus.data.branch_code,
            name: localNodeStatus.data.branch_name,
          })
        : fallbackBranch.label;
  const scopeTitle =
    !resolvedBranch &&
    localNodeStatus.data?.branch_id !== overview?.branch_id &&
    overview?.branch_id
      ? fallbackBranch.title
      : undefined;

  const showTrialChecklist =
    Boolean(overview) &&
    isAdmin &&
    !isChecklistDismissed &&
    (overview?.active_products_count === 0 ||
      overview?.month_sales_count === 0);

  const handleDismissChecklist = () => {
    tokenStorage.setTrialChecklistDismissed(orgId, true);
    setDismissedForOrg(orgId);
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Main"
        title="Home"
        description="Today's sales, stock alerts, and items that need your attention."
        status={
          <div className="flex min-h-6 flex-wrap items-center gap-2">
            {overview ? (
              <>
                <span title={scopeTitle}>
                  <Badge variant="info" dot>
                    {scopeLabel}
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
            runtime={effectiveRuntime}
            isAdmin={isAdmin}
            canReadSales={canReadSales}
            canReadInventory={canReadInventory}
            canWriteInventory={canWriteInventory}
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
        showInitialSkeleton ? (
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
          isUpdating={isBackgroundUpdating}
          className="flex flex-col gap-5"
        >
          {showTrialChecklist ? (
            <TrialQuickStartCard
              overview={overview}
              runtime={effectiveRuntime}
              productsPath={productsPath}
              inventoryPath={inventoryPath}
              salesOrdersPath={salesOrdersPath}
              employeesPath={employeesPath}
              onDismiss={handleDismissChecklist}
            />
          ) : null}

          <DashboardSalesSection
            overview={overview}
            salesInvoicesPath={salesInvoicesPath}
            inventoryPath={inventoryPath}
            canReadSales={canReadSales}
            canReadInventory={canReadInventory}
            isCashier={isCashier}
          />

          <DashboardNeedsAttentionStrip
            overview={overview}
            salesReturnsPath={salesReturnsPath}
            canReadSales={canReadSales}
            auditPath={auditPath}
            canViewSync={canViewSync}
            aiPath={showAiInsights ? aiPath : undefined}
            pendingAiApprovalsCount={pendingAiApprovalsCount}
            pendingAiApprovalsLabel={pendingAiApprovalsLabel}
          />
        </UpdatingSurface>
      ) : null}

      {showAiInsights ? (
        <DashboardAiInsightsSection
          activeBranchId={activeBranchId}
          productsPath={productsPath}
          aiPath={aiPath}
          auditPath={auditPath}
        />
      ) : null}
    </div>
  );
}
