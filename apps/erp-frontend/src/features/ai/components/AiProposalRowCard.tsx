import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import type { BrainActionProposal } from '../../../lib/api/brainSchemas';
import { useProductLookupQuery } from '../../../lib/api/catalogLookup';
import {
  formatLocalTimestamp,
  getBrainProposalStatusMeta,
} from '../../../lib/formatters/brainLabels';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { formatReorderBaseDisplay } from '../../../lib/formatters/reorderUnitMath';
import type { Product } from '../../../types/api';

export interface AiProposalRowCardProps {
  readonly proposal: BrainActionProposal;
  readonly knownProduct?: Product | null;
  readonly allowLookupFallback?: boolean;
  readonly branchNameMap?: ReadonlyMap<string, string>;
  readonly canApprove: boolean;
  readonly isPlaceholderData?: boolean;
  readonly flush?: boolean;
  readonly onInspectProposal: (
    proposal: BrainActionProposal,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

function getActionLabel(proposal: BrainActionProposal, canApprove: boolean) {
  if (!canApprove || proposal.tool_name !== 'upsert_reorder_rule') {
    return 'View Details';
  }
  if (proposal.status === 'pending') return 'Review & Approve';
  if (proposal.status === 'failed') return 'Verify & Retry';
  return 'View Details';
}

/** Single AI proposal row with bounded product-lookup fallback. */
export function AiProposalRowCard({
  proposal,
  knownProduct,
  allowLookupFallback = true,
  branchNameMap,
  canApprove,
  isPlaceholderData = false,
  flush = false,
  onInspectProposal,
}: AiProposalRowCardProps) {
  const args =
    proposal.tool_name === 'upsert_reorder_rule' ? proposal.arguments : null;
  const productQuery = useProductLookupQuery(args?.product_id, {
    enabled: allowLookupFallback && args !== null && !knownProduct,
  });
  const product = knownProduct ?? productQuery.data ?? null;
  const fallback = args
    ? formatFallbackEntityLabel('product', args.product_id)
    : null;
  const branchLabel = args
    ? (branchNameMap?.get(args.branch_id) ?? null)
    : null;
  const statusMeta = getBrainProposalStatusMeta(proposal.status);
  const title = product?.name ?? fallback?.label ?? 'Purchase Order Suggestion';
  const rowClass = flush
    ? 'bg-surface hover:bg-background/50 flex flex-col gap-2 px-5 py-3.5 transition-colors duration-150'
    : 'border-border bg-surface hover:border-border-strong flex flex-col gap-2 rounded-md border px-4 py-3.5 transition-colors duration-150';

  return (
    <article className={rowClass}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <Badge variant={statusMeta.variant} dot>
            {statusMeta.label}
          </Badge>
          <span
            className="text-body-sm text-text truncate font-semibold"
            title={product?.name ?? fallback?.title ?? title}
          >
            {title}
          </span>
          {branchLabel ? (
            <span
              className="text-caption text-text-secondary truncate"
              title={branchLabel}
            >
              · {branchLabel}
            </span>
          ) : null}
        </div>
        <span className="text-caption text-text-muted tabular-nums">
          Created {formatLocalTimestamp(proposal.created_at)}
        </span>
      </div>

      {args ? (
        <p className="text-body-sm text-text-secondary tabular-nums">
          Suggested reorder point:{' '}
          <strong className="text-text font-semibold">
            {formatReorderBaseDisplay(args.reorder_point_base, product)}
          </strong>{' '}
          · Reorder qty:{' '}
          <strong className="text-text font-semibold">
            {formatReorderBaseDisplay(args.reorder_quantity_base, product)}
          </strong>
          {args.max_quantity_base !== null
            ? ` · Max: ${formatReorderBaseDisplay(args.max_quantity_base, product)}`
            : ''}
        </p>
      ) : (
        <p className="text-body-sm text-text-secondary">
          This suggestion type is view-only and cannot be executed directly yet.
        </p>
      )}

      <p
        className="text-body-sm text-text-muted line-clamp-2 [overflow-wrap:anywhere]"
        title={proposal.reason}
      >
        {proposal.reason}
      </p>

      <div className="flex flex-wrap items-center justify-between gap-2 pt-0.5">
        <span className="text-caption text-text-muted tabular-nums">
          {proposal.status === 'pending'
            ? `Expires ${formatLocalTimestamp(proposal.expires_at)}`
            : `Updated ${formatLocalTimestamp(proposal.created_at)}`}
        </span>
        <Button
          variant={
            canApprove && proposal.status === 'pending'
              ? 'primary'
              : 'secondary'
          }
          size="xs"
          disabled={isPlaceholderData}
          onClick={() => onInspectProposal(proposal, product, branchLabel)}
        >
          {getActionLabel(proposal, canApprove)}
        </Button>
      </div>
    </article>
  );
}
