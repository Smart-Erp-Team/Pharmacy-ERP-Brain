import { useMemo } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useAllBranchesQuery } from '../../branches';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { useBrainProposalsQuery } from '../../../lib/api/useBrain';
import { useAiAuditTab } from './useAiAuditTab';

export type AiInsightsTabId = 'alerts' | 'approvals' | 'forecasts';

export const AI_TAB_LABELS: Readonly<Record<AiInsightsTabId, string>> = {
  alerts: 'Smart Alerts',
  approvals: 'Pending Approvals',
  forecasts: 'Demand Forecasts',
};

const LABEL_TO_TAB = new Map<string, AiInsightsTabId>([
  [AI_TAB_LABELS.alerts, 'alerts'],
  [AI_TAB_LABELS.approvals, 'approvals'],
  [AI_TAB_LABELS.forecasts, 'forecasts'],
]);

function parseAiTabId(value: string | null): AiInsightsTabId {
  if (value === 'approvals' || value === 'forecasts' || value === 'alerts') {
    return value;
  }
  return 'alerts';
}

export function useAiInsightsPage() {
  const { branchScope, branchIds } = useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const activeTab = parseAiTabId(searchParams.get('tab'));

  const branchesQuery = useAllBranchesQuery({ include_inactive: true });
  const allowedBranches = useMemo(() => {
    const all = branchesQuery.data ?? [];
    if (branchScope === 'ALL') return all;
    const allowed = new Set(branchIds);
    return all.filter((branch) => allowed.has(branch.branch_id));
  }, [branchIds, branchScope, branchesQuery.data]);

  const workspace = useAiAuditTab(allowedBranches);
  const pendingProposalsQuery = useBrainProposalsQuery({
    status: 'pending',
    limit: 200,
  });

  const rawPending = pendingProposalsQuery.data?.items ?? [];
  const pendingCount = workspace.effectiveBranchId
    ? rawPending.filter(
        (proposal) =>
          proposal.tool_name === 'upsert_reorder_rule' &&
          proposal.arguments.branch_id === workspace.effectiveBranchId
      ).length
    : rawPending.length;
  const pendingCountLabel =
    rawPending.length >= 200 && pendingCount > 0
      ? `${pendingCount}+`
      : String(pendingCount);

  const branchesError = branchesQuery.isError
    ? queryErrorFeedback(branchesQuery.error, {
        fallbackTitle: 'Unable to load branches',
        fallbackMessage: 'Could not load the branch list.',
      })
    : null;

  const setActiveTab = (nextTab: AiInsightsTabId) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', nextTab);
    setSearchParams(next, { replace: true });
  };

  const handleTabLabelChange = (label: string) => {
    const nextTab = LABEL_TO_TAB.get(label);
    if (nextTab) {
      setActiveTab(nextTab);
    }
  };

  return {
    activeTab,
    setActiveTab,
    handleTabLabelChange,
    allowedBranches,
    branchesQuery,
    branchesError,
    pendingCount,
    pendingCountLabel,
    ...workspace,
  };
}
