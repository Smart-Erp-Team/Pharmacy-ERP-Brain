import { Card } from '../../../components/ui/Card';
import { Tabs } from '../../../components/ui/Tabs';
import type { Branch } from '../../../types/api';
import { useAiAuditTab, type AiAuditSubView } from '../hooks/useAiAuditTab';
import { AiBranchSelect } from './AiBranchSelect';
import { AiInsightsListPanel } from './AiInsightsListPanel';
import { AiProposalsReviewPanel } from './AiProposalsReviewPanel';
import { AiSystemHealthCard } from './AiSystemHealthCard';
import { ReorderProposalModal } from './ReorderProposalModal';

const SUB_VIEW_LABELS: Readonly<Record<AiAuditSubView, string>> = {
  approvals: 'Approvals',
  alerts: 'All Alerts',
};

const TAB_LABELS: readonly string[] = [
  SUB_VIEW_LABELS.approvals,
  SUB_VIEW_LABELS.alerts,
];

export interface AiAuditTabPanelProps {
  readonly branches: readonly Branch[];
  readonly productsPath?: string;
}

/**
 * Audit & Settings `AI Alerts & Approvals` power-room tab panel composing
 * Approvals queue, All Alerts list, lazy Admin Job Health, and one shared
 * `ReorderProposalModal`.
 */
export function AiAuditTabPanel({
  branches,
  productsPath,
}: AiAuditTabPanelProps) {
  const state = useAiAuditTab(branches);
  const clearBranch = state.effectiveBranchId
    ? () => state.setSelectedBranchId('')
    : undefined;

  const subViewTabs = (
    <Tabs
      variant="segmented"
      labels={TAB_LABELS}
      activeLabel={SUB_VIEW_LABELS[state.subView]}
      onChange={(label) =>
        state.setSubView(
          label === SUB_VIEW_LABELS.alerts ? 'alerts' : 'approvals'
        )
      }
    />
  );

  const branchFilter =
    branches.length > 0 ? (
      <AiBranchSelect
        value={state.effectiveBranchId}
        options={state.branchOptions}
        onChange={state.setSelectedBranchId}
      />
    ) : undefined;

  return (
    <div className="flex flex-col gap-4">
      <Card className="overflow-hidden">
        {state.subView === 'approvals' ? (
          <AiProposalsReviewPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            toolbarStart={subViewTabs}
            branchFilter={branchFilter}
            onClearBranch={clearBranch}
            onInspectProposal={state.openProposalModal}
          />
        ) : (
          <AiInsightsListPanel
            branchId={state.effectiveBranchId}
            branchNameMap={state.branchNameMap}
            productMap={state.productMap}
            allowLookupFallback={state.allowLookupFallback}
            productsPath={productsPath}
            toolbarStart={subViewTabs}
            branchFilter={branchFilter}
            onClearBranch={clearBranch}
            onReviewRecommendation={state.openRecommendationModal}
          />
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
