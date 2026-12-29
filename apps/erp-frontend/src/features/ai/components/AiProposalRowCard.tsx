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
  readonly onInspectProposal: (
    proposal: BrainActionProposal,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

function getActionLabel(
  proposal: BrainActionProposal,
  canApprove: boolean
): string {
  if (!canApprove || proposal.tool_name !== 'upsert_reorder_rule') {
    return 'View Details';
  }
  if (proposal.status === 'pending') {
    return 'Review & Approve';
  }
  if (proposal.status === 'failed') {
    return 'Verify & Retry';
  }
  return 'View Details';
}

/**
 * Single AI proposal row card with bounded product-lookup fallback when the
 * product is absent from the parent's cached catalog page.
 */
export function AiProposalRowCard({
  proposal,
  knownProduct,
  allowLookupFallback = true,
  branchNameMap,
  canApprove,
  isPlaceholderData = false,
  onInspectProposal,
}: AiProposalRowCardProps) {
  const reorderArgs =
    proposal.tool_name === 'upsert_reorder_rule' ? proposal.arguments : null;
  const productQuery = useProductLookupQuery(reorderArgs?.product_id, {
    enabled: allowLookupFallback && reorderArgs !== null && !knownProduct,
  });
  const product = knownProduct ?? productQuery.data ?? null;
  const fallback = reorderArgs
    ? formatFallbackEntityLabel('product', reorderArgs.product_id)
    : null;
  const branchLabel = reorderArgs
    ? (branchNameMap?.get(reorderArgs.branch_id) ?? null)
    : null;
  const statusMeta = getBrainProposalStatusMeta(proposal.status);
  const titleText =
    product?.name ?? fallback?.label ?? 'Purchase Order Suggestion';
  const actionLabel = getActionLabel(proposal, canApprove);
  const isPrimaryAction =
    canApprove &&
    reorderArgs !== null &&
    (proposal.status === 'pending' || proposal.status === 'failed');

  return (
    <article className="border-border bg-surface flex flex-col gap-2 rounded-md border px-3.5 py-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <Badge variant={statusMeta.variant} dot>
            {statusMeta.label}
          </Badge>
          <span
            className="text-body text-text truncate font-semibold"
            title={product ? undefined : fallback?.title}
          >
            {titleText}
          </span>
          {branchLabel ? (
            <span className="text-body-sm text-text-secondary truncate">
              · {branchLabel}
            </span>
          ) : null}
        </div>
        <span className="text-caption text-text-muted tabular-nums">
          Created {formatLocalTimestamp(proposal.created_at)}
        </span>
      </div>

      {reorderArgs ? (
        <p className="text-body-sm text-text-secondary tabular-nums">
          Suggested reorder point:{' '}
          <strong className="text-text font-semibold">
            {formatReorderBaseDisplay(reorderArgs.reorder_point_base, product)}
          </strong>{' '}
          · Reorder qty:{' '}
          <strong className="text-text font-semibold">
            {formatReorderBaseDisplay(
              reorderArgs.reorder_quantity_base,
              product
            )}
          </strong>
          {reorderArgs.max_quantity_base !== null
            ? ` · Max: ${formatReorderBaseDisplay(reorderArgs.max_quantity_base, product)}`
            : ''}
        </p>
      ) : (
        <p className="text-body-sm text-text-secondary">
          This suggestion type is view-only and cannot be executed directly yet.
        </p>
      )}

      <p className="text-body-sm text-text-muted line-clamp-2 [overflow-wrap:anywhere]">
        {proposal.reason}
      </p>

      <div className="flex flex-wrap items-center justify-between gap-2 pt-0.5">
        <span className="text-caption text-text-muted tabular-nums">
          {proposal.status === 'pending'
            ? `Expires ${formatLocalTimestamp(proposal.expires_at)}`
            : `Updated ${formatLocalTimestamp(proposal.created_at)}`}
        </span>
        <Button
          variant={isPrimaryAction ? 'primary' : 'secondary'}
          size="xs"
          disabled={isPlaceholderData}
          onClick={() => onInspectProposal(proposal, product, branchLabel)}
        >
          {actionLabel}
        </Button>
      </div>
    </article>
  );
}
