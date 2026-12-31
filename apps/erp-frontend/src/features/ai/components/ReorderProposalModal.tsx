import { Clock, Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import type {
  BrainActionProposal,
  BrainRecommendation,
} from '../../../lib/api/brainSchemas';
import { BRAIN_REJECTION_REASON_OPTIONS } from '../../../lib/formatters/brainLabels';
import type { Product } from '../../../types/api';
import { useReorderProposalModal } from '../hooks/useReorderProposalModal';
import { ProposalDiffTable } from './ProposalDiffTable';
import { ProposalOutcomeBanner } from './ProposalOutcomeBanner';

export interface ReorderProposalModalProps {
  readonly open: boolean;
  readonly onClose: () => void;
  readonly proposal?: BrainActionProposal | null;
  readonly recommendation?: BrainRecommendation | null;
  readonly product?: Product | null;
  readonly branchLabel?: string | null;
  readonly productsPath?: string;
  readonly onApproved?: () => void;
}

/**
 * Shared Human-in-the-Loop review modal for AI reorder-rule proposals.
 * Never executes changes automatically; requires explicit user approval.
 */
export function ReorderProposalModal(props: ReorderProposalModalProps) {
  const { open, onClose } = props;
  const state = useReorderProposalModal(props);

  const footer = (
    <div className="flex w-full flex-wrap items-center justify-between gap-2">
      <Button variant="ghost" onClick={onClose} disabled={state.isBusy}>
        Close
      </Button>
      <div className="flex flex-wrap items-center gap-2">
        <Button
          variant="secondary"
          disabled={!state.canReject || state.isBusy}
          isLoading={state.isRejecting}
          onClick={() => void state.handleReject()}
        >
          Reject Suggestion
        </Button>
        <Button
          variant="primary"
          disabled={!state.canApprove || state.isBusy}
          isLoading={state.isApproving}
          onClick={() => void state.handleApprove()}
        >
          {state.approveLabel}
        </Button>
      </div>
    </div>
  );

  return (
    <Modal
      open={open}
      onClose={onClose}
      closeDisabled={state.isBusy}
      size="lg"
      eyebrow="AI Reorder Review"
      title="Review Suggested Reorder Rule"
      icon={<Sparkles className="text-ai h-5 w-5" aria-hidden="true" />}
      footer={footer}
    >
      <div className="flex flex-col gap-4">
        <div className="border-border bg-background/60 flex flex-wrap items-center justify-between gap-2 rounded-md border px-3.5 py-2.5">
          <p className="text-body-sm text-text font-semibold">
            {state.contextLine}
          </p>
          {state.statusMeta ? (
            <Badge variant={state.statusMeta.variant} dot>
              {state.statusMeta.label}
            </Badge>
          ) : null}
        </div>

        <ProposalOutcomeBanner
          actionResult={state.actionResult}
          errorFeedback={state.errorFeedback}
          rejectedDone={state.rejectedDone}
          isRefreshingHash={state.isRefreshingHash}
          isPendingExpired={state.isPendingExpired}
          hasBranchAccess={state.hasBranchAccess}
          isUnsupportedTool={state.isUnsupportedTool}
          reorderLevelsHref={state.reorderLevelsHref}
        />

        {state.isCreatingProposal && !state.activeProposal ? (
          <div className="flex flex-col gap-2" aria-label="Loading suggestion">
            <Skeleton className="h-9 w-full" />
            <Skeleton className="h-24 w-full" />
          </div>
        ) : null}

        {state.reorderArgs ? (
          <ProposalDiffTable
            suggested={state.reorderArgs}
            currentRule={state.reorderRuleQuery.data}
            isLoadingCurrent={state.reorderRuleQuery.isPending}
            currentLoadError={state.reorderRuleQuery.isError}
            product={state.resolvedProduct}
          />
        ) : null}

        {state.activeProposal ? (
          <section
            aria-label="AI Rationale"
            className="border-border border-l-ai bg-surface rounded-md border border-l-[3px] px-4 py-3"
          >
            <p className="text-caption text-ai font-semibold tracking-wide uppercase">
              AI Rationale (automated note)
            </p>
            <p className="text-body-sm text-text-secondary mt-1.5 leading-relaxed [overflow-wrap:anywhere] whitespace-pre-wrap">
              {state.activeProposal.reason}
            </p>
          </section>
        ) : null}

        {state.expiry ? (
          <p
            title={state.expiry.localTimestamp}
            className="text-caption text-text-muted inline-flex items-center gap-1.5 tabular-nums"
          >
            <Clock className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            <span>{state.expiry.label}</span>
          </p>
        ) : null}

        {state.canReject ? (
          <Select
            label="Rejection reason (optional)"
            value={state.rejectReason}
            disabled={state.isBusy}
            options={BRAIN_REJECTION_REASON_OPTIONS}
            onChange={(event) => state.onRejectReasonChange(event.target.value)}
          />
        ) : null}
      </div>
    </Modal>
  );
}
