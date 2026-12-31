import { useState } from 'react';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { useBrainProposalsQuery } from '../../../lib/api/useBrain';
import { useLocalNodeStatusQuery } from '../../../lib/api/useLocalNode';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import {
  canReadBrainInsights,
  canRetrySync,
} from '../../../lib/auth/permissions';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { useBranchesQuery } from '../../branches';
import { useDashboardOverviewQuery } from './useDashboardOverview';

export function useDashboardPageState(aiPath?: string) {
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

  return {
    activeBranchId,
    overviewQuery,
    overview,
    effectiveRuntime,
    showInitialSkeleton,
    isBackgroundUpdating,
    isAdmin,
    isCashier,
    canReadInventory,
    canWriteInventory,
    canReadSales,
    showAiInsights,
    canViewSync,
    pendingAiApprovalsCount,
    pendingAiApprovalsLabel,
    scopeLabel,
    scopeTitle,
    showTrialChecklist,
    handleDismissChecklist,
  };
}
