import { Card } from '../../../components/ui/Card';
import { Select } from '../../../components/ui/Select';
import { Tabs } from '../../../components/ui/Tabs';
import type { Branch } from '../../../types/api';
import { useAiAuditTab, type AiAuditSubView } from '../hooks/useAiAuditTab';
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

  return (
    <div className="flex flex-col gap-4">
      <Card className="p-5">
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-end justify-between gap-3">
            <Tabs
              labels={TAB_LABELS}
              activeLabel={SUB_VIEW_LABELS[state.subView]}
              onChange={(label) =>
                state.setSubView(
                  label === SUB_VIEW_LABELS.alerts ? 'alerts' : 'approvals'
                )
              }
            />

            {branches.length > 0 ? (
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

          {state.subView === 'approvals' ? (
            <AiProposalsReviewPanel
              branchId={state.effectiveBranchId}
              branchNameMap={state.branchNameMap}
              productMap={state.productMap}
              allowLookupFallback={state.allowLookupFallback}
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
              onClearBranch={clearBranch}
              onReviewRecommendation={state.openRecommendationModal}
            />
          )}
        </div>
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
