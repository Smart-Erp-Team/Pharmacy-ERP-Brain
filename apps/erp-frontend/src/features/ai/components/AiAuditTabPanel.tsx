import { Card } from '../../../components/ui/Card';
import { Select } from '../../../components/ui/Select';
import type { Branch } from '../../../types/api';
import { useAiAuditTab, type AiAuditSubView } from '../hooks/useAiAuditTab';
import { AiInsightsListPanel } from './AiInsightsListPanel';
import { AiProposalsReviewPanel } from './AiProposalsReviewPanel';
import { AiSystemHealthCard } from './AiSystemHealthCard';
import { ReorderProposalModal } from './ReorderProposalModal';

const SUB_VIEW_OPTIONS: readonly {
  readonly id: AiAuditSubView;
  readonly label: string;
}[] = [
  { id: 'approvals', label: 'Approvals' },
  { id: 'alerts', label: 'All Alerts' },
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

  return (
    <div className="flex flex-col gap-4">
      <Card className="p-5">
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-end justify-between gap-3">
            <div
              role="group"
              aria-label="AI workspace view"
              className="bg-background border-border/70 inline-flex items-center gap-1 rounded-md border p-1"
            >
              {SUB_VIEW_OPTIONS.map((option) => {
                const isActive = state.subView === option.id;
                return (
                  <button
                    key={option.id}
                    type="button"
                    aria-pressed={isActive}
                    onClick={() => state.setSubView(option.id)}
                    className={`text-body focus-visible:ring-primary/40 cursor-pointer rounded-sm px-3 py-1.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:outline-none ${
                      isActive
                        ? 'bg-surface text-text shadow-sm'
                        : 'text-text-secondary hover:text-text'
                    }`}
                  >
                    {option.label}
                  </button>
                );
              })}
            </div>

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
              onInspectProposal={state.openProposalModal}
            />
          ) : (
            <AiInsightsListPanel
              branchId={state.effectiveBranchId}
              branchNameMap={state.branchNameMap}
              productMap={state.productMap}
              allowLookupFallback={state.allowLookupFallback}
              productsPath={productsPath}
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
