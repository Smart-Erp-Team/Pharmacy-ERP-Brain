import { useState } from 'react';
import { Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import type {
  BrainRecommendation,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import {
  useBrainAccess,
  useBrainRecommendationsQuery,
} from '../../../lib/api/useBrain';
import { formatReorderBaseDisplay } from '../../../lib/formatters/reorderUnitMath';
import type { Product, ReorderRule } from '../../../types/api';
import { ReorderProposalModal } from '../../ai';
import { AiReorderCalcDetails } from './AiReorderCalcDetails';

export interface AiReorderSuggestionBannerProps {
  readonly product: Product;
  readonly branchId: string;
  readonly branchLabel?: string | null;
  readonly currentRule: ReorderRule | null;
  readonly onApproved?: () => void;
}

function pickNewestRec(
  items: readonly BrainRecommendation[] | undefined,
  productId: string,
  branchId: string
): BrainUpsertReorderRuleRecommendation | null {
  const matches = (items ?? []).filter(
    (item): item is BrainUpsertReorderRuleRecommendation =>
      item.recommendation_type === 'upsert_reorder_rule' &&
      item.status === 'active' &&
      item.product_id === productId &&
      item.branch_id === branchId
  );
  if (!matches.length) return null;
  return [...matches].sort(
    (a, b) => Date.parse(b.generated_at) - Date.parse(a.generated_at)
  )[0];
}

export function AiReorderSuggestionBanner({
  product,
  branchId,
  branchLabel,
  currentRule,
  onApproved,
}: AiReorderSuggestionBannerProps) {
  const { canApproveProposals } = useBrainAccess();
  const [modalOpen, setModalOpen] = useState(false);
  const query = useBrainRecommendationsQuery(
    {
      status: 'active',
      product_id: product.product_id,
      branch_id: branchId,
      limit: 5,
    },
    { enabled: canApproveProposals && branchId.trim().length > 0 }
  );

  if (!canApproveProposals || query.isLoading || query.isError) return null;
  const rec = pickNewestRec(query.data?.items, product.product_id, branchId);
  if (!rec) return null;

  const s = rec.reorder_rule;
  const isActive =
    currentRule !== null &&
    currentRule.is_active &&
    currentRule.reorder_point_base === s.reorder_point_base &&
    currentRule.reorder_quantity_base === s.reorder_quantity_base &&
    (currentRule.max_quantity_base ?? null) === (s.max_quantity_base ?? null);

  if (isActive) {
    return (
      <div className="border-ai/25 bg-ai-soft/60 flex flex-wrap items-center gap-2 rounded-md border px-3 py-2">
        <Sparkles className="text-ai h-4 w-4 shrink-0" aria-hidden="true" />
        <Badge variant="ai">Suggested reorder level already active</Badge>
      </div>
    );
  }

  const metrics = [
    ['Reorder point', formatReorderBaseDisplay(s.reorder_point_base, product)],
    [
      'Reorder quantity',
      formatReorderBaseDisplay(s.reorder_quantity_base, product),
    ],
    [
      'Max stock cap',
      s.max_quantity_base !== null
        ? formatReorderBaseDisplay(s.max_quantity_base, product)
        : 'No cap',
    ],
  ] as const;

  return (
    <>
      <section
        aria-label="AI Reorder Suggestion"
        className="border-ai/25 bg-ai-soft/60 flex flex-col gap-3 rounded-md border p-3.5"
      >
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div className="flex items-center gap-2">
            <Sparkles className="text-ai h-4 w-4 shrink-0" aria-hidden="true" />
            <p className="text-body text-text font-semibold">
              AI Reorder Suggestion
            </p>
          </div>
          <Button variant="ai" size="sm" onClick={() => setModalOpen(true)}>
            Review &amp; Approve Suggestion
          </Button>
        </div>
        <div className="text-body-sm text-text grid grid-cols-1 gap-2 sm:grid-cols-3">
          {metrics.map(([label, value]) => (
            <div key={label}>
              <span className="text-text-secondary block">{label}</span>
              <span className="font-semibold tabular-nums">{value}</span>
            </div>
          ))}
        </div>
        {rec.calculation ? (
          <AiReorderCalcDetails
            calculation={rec.calculation}
            product={product}
          />
        ) : null}
      </section>
      <ReorderProposalModal
        open={modalOpen}
        onClose={() => setModalOpen(false)}
        recommendation={rec}
        product={product}
        branchLabel={branchLabel}
        onApproved={onApproved}
      />
    </>
  );
}
