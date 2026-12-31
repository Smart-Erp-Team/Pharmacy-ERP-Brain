import { useMemo, useState, type ReactNode } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Pagination } from '../../../components/ui/Pagination';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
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
import { AiListToolbar } from './AiListToolbar';
import { AiProposalRowCard } from './AiProposalRowCard';
import { AiQueryStatePanel } from './AiQueryStatePanel';

const FETCH_LIMIT = 200;
const PAGE_SIZE = 10;
const isProposalStatus = (v: string): v is BrainProposalStatus =>
  BRAIN_PROPOSAL_STATUS_OPTIONS.some((o) => o.value === v);

export interface AiProposalsReviewPanelProps {
  readonly branchId: string;
  readonly branchNameMap: ReadonlyMap<string, string>;
  readonly productMap: ReadonlyMap<string, Product>;
  readonly allowLookupFallback?: boolean;
  readonly toolbarStart?: ReactNode;
  readonly branchFilter?: ReactNode;
  readonly onClearBranch?: () => void;
  readonly onInspectProposal: (
    proposal: BrainActionProposal,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

/** AI reorder-rule approvals queue inside a cohesive SaaS Data Card. */
export function AiProposalsReviewPanel(props: AiProposalsReviewPanelProps) {
  const { branchId, branchNameMap, productMap, onClearBranch } = props;
  const access = useBrainAccess();
  const [status, setStatus] = useState<BrainProposalStatus>('pending');
  const [page, setPage] = useState(1);
  const query = useBrainProposalsQuery({ status, limit: FETCH_LIMIT });
  const filtered = useMemo(() => {
    const raw = query.data?.items ?? [];
    if (!branchId) return raw;
    return raw.filter(
      (p) =>
        p.tool_name === 'upsert_reorder_rule' &&
        p.arguments.branch_id === branchId
    );
  }, [branchId, query.data?.items]);
  const totalPages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE));
  const safePage = Math.min(page, totalPages);
  const pageItems = filtered.slice(
    (safePage - 1) * PAGE_SIZE,
    safePage * PAGE_SIZE
  );
  const statusLabel = getBrainProposalStatusMeta(status).label.toLowerCase();
  const isSaturated = (query.data?.items.length ?? 0) >= FETCH_LIMIT;
  const hasFilters =
    status !== 'pending' || (branchId !== '' && Boolean(onClearBranch));
  const clearAll = () => {
    setStatus('pending');
    setPage(1);
    onClearBranch?.();
  };

  return (
    <div className="flex flex-col">
      <AiListToolbar
        filterLabel="Approval status"
        filterValue={status}
        filterOptions={BRAIN_PROPOSAL_STATUS_OPTIONS}
        toolbarStart={props.toolbarStart}
        branchFilter={props.branchFilter}
        onFilterChange={(v) => {
          if (isProposalStatus(v)) {
            setStatus(v);
            setPage(1);
          }
        }}
        secondaryNote={
          isSaturated ? (
            <p className="text-caption text-text-muted tabular-nums">
              Showing up to {FETCH_LIMIT} most recent {statusLabel} suggestions.
            </p>
          ) : undefined
        }
      />
      <AiQueryStatePanel
        padded
        isOffline={!access.isOnline && !query.data}
        isPending={query.isPending}
        isFetching={query.isFetching}
        isEmpty={filtered.length === 0}
        errorFeedback={query.isError ? formatBrainError(query.error) : null}
        onRetry={() => void query.refetch()}
        offlineTitle="AI approvals paused offline"
        offlineMessage="Reconnect to Central Office to load reorder rule approvals."
        loadingLabel="Loading AI approvals"
        emptyTitle={`No ${statusLabel} suggestions`}
        emptyDescription="There are no AI reorder suggestions matching the current status and branch filters."
        emptyAction={
          hasFilters ? <ClearFiltersButton onClick={clearAll} /> : undefined
        }
      >
        <div className="divide-border divide-y">
          {pageItems.map((p) => (
            <AiProposalRowCard
              key={p.id}
              flush
              proposal={p}
              knownProduct={
                p.tool_name === 'upsert_reorder_rule'
                  ? productMap.get(p.arguments.product_id)
                  : null
              }
              allowLookupFallback={props.allowLookupFallback ?? true}
              branchNameMap={branchNameMap}
              canApprove={access.canApproveProposals}
              isPlaceholderData={query.isPlaceholderData}
              onInspectProposal={props.onInspectProposal}
            />
          ))}
        </div>
        <TableCardFooter>
          <Pagination
            page={safePage}
            pageSize={PAGE_SIZE}
            itemCount={filtered.length}
            hasNextPage={safePage < totalPages}
            isDisabled={query.isPlaceholderData}
            onPageChange={setPage}
          />
        </TableCardFooter>
      </AiQueryStatePanel>
    </div>
  );
}
