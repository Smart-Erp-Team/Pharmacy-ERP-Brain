import { useMemo, useState } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Pagination } from '../../../components/ui/Pagination';
import { Select } from '../../../components/ui/Select';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import type {
  BrainActionProposal,
  BrainProposalStatus,
} from '../../../lib/api/brainSchemas';
import {
  useBrainAccess,
  useBrainProposalsQuery,
} from '../../../lib/api/useBrain';
import {
  BRAIN_PROPOSAL_STATUS_OPTIONS,
  getBrainProposalStatusMeta,
} from '../../../lib/formatters/brainLabels';
import type { Product } from '../../../types/api';
import { AiProposalRowCard } from './AiProposalRowCard';
import { AiQueryStatePanel } from './AiQueryStatePanel';

const PROPOSALS_FETCH_LIMIT = 200;
const PROPOSALS_PAGE_SIZE = 10;

export interface AiProposalsReviewPanelProps {
  readonly branchId: string;
  readonly branchNameMap: ReadonlyMap<string, string>;
  readonly productMap: ReadonlyMap<string, Product>;
  readonly allowLookupFallback?: boolean;
  readonly onClearBranch?: () => void;
  readonly onInspectProposal: (
    proposal: BrainActionProposal,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

const isBrainProposalStatus = (value: string): value is BrainProposalStatus =>
  BRAIN_PROPOSAL_STATUS_OPTIONS.some((option) => option.value === value);

/** AI reorder-rule approvals queue with 8 statuses, branch filter, and pagination. */
export function AiProposalsReviewPanel({
  branchId,
  branchNameMap,
  productMap,
  allowLookupFallback = true,
  onClearBranch,
  onInspectProposal,
}: AiProposalsReviewPanelProps) {
  const access = useBrainAccess();
  const [status, setStatus] = useState<BrainProposalStatus>('pending');
  const [page, setPage] = useState(1);
  const proposalsQuery = useBrainProposalsQuery({
    status,
    limit: PROPOSALS_FETCH_LIMIT,
  });

  const filteredItems = useMemo(() => {
    const raw = proposalsQuery.data?.items ?? [];
    if (!branchId) return raw;
    return raw.filter(
      (p) =>
        p.tool_name === 'upsert_reorder_rule' &&
        p.arguments.branch_id === branchId
    );
  }, [branchId, proposalsQuery.data?.items]);

  const totalPages = Math.max(
    1,
    Math.ceil(filteredItems.length / PROPOSALS_PAGE_SIZE)
  );
  const safePage = Math.min(page, totalPages);
  const pageItems = filteredItems.slice(
    (safePage - 1) * PROPOSALS_PAGE_SIZE,
    safePage * PROPOSALS_PAGE_SIZE
  );
  const errorFeedback = proposalsQuery.isError
    ? formatBrainError(proposalsQuery.error)
    : null;
  const statusLabel = getBrainProposalStatusMeta(status).label.toLowerCase();
  const isSaturated =
    (proposalsQuery.data?.items.length ?? 0) >= PROPOSALS_FETCH_LIMIT;
  const hasActiveFilters =
    status !== 'pending' || (branchId !== '' && Boolean(onClearBranch));

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div className="w-full max-w-xs">
          <Select
            label="Approval status"
            value={status}
            options={BRAIN_PROPOSAL_STATUS_OPTIONS}
            onChange={(event) => {
              if (isBrainProposalStatus(event.target.value)) {
                setStatus(event.target.value);
                setPage(1);
              }
            }}
          />
        </div>
        {isSaturated ? (
          <p className="text-caption text-text-muted">
            Showing up to {PROPOSALS_FETCH_LIMIT} most recent {statusLabel}{' '}
            suggestions.
          </p>
        ) : null}
      </div>

      <AiQueryStatePanel
        isOffline={!access.isOnline && !proposalsQuery.data}
        isPending={proposalsQuery.isPending}
        isFetching={proposalsQuery.isFetching}
        isEmpty={filteredItems.length === 0}
        errorFeedback={errorFeedback}
        onRetry={() => void proposalsQuery.refetch()}
        offlineTitle="AI approvals paused offline"
        offlineMessage="Reconnect to Central Office to load reorder rule approvals."
        loadingLabel="Loading AI approvals"
        emptyTitle={`No ${statusLabel} suggestions`}
        emptyDescription="There are no AI reorder suggestions matching the current status and branch filters."
        emptyAction={
          hasActiveFilters ? (
            <ClearFiltersButton
              onClick={() => {
                setStatus('pending');
                setPage(1);
                onClearBranch?.();
              }}
            />
          ) : undefined
        }
      >
        <div className="flex flex-col gap-2.5">
          {pageItems.map((p) => (
            <AiProposalRowCard
              key={p.id}
              proposal={p}
              knownProduct={
                p.tool_name === 'upsert_reorder_rule'
                  ? productMap.get(p.arguments.product_id)
                  : null
              }
              allowLookupFallback={allowLookupFallback}
              branchNameMap={branchNameMap}
              canApprove={access.canApproveProposals}
              isPlaceholderData={proposalsQuery.isPlaceholderData}
              onInspectProposal={onInspectProposal}
            />
          ))}
        </div>
        <Pagination
          page={safePage}
          pageSize={PROPOSALS_PAGE_SIZE}
          itemCount={filteredItems.length}
          hasNextPage={safePage < totalPages}
          isDisabled={proposalsQuery.isPlaceholderData}
          onPageChange={setPage}
        />
      </AiQueryStatePanel>
    </div>
  );
}
