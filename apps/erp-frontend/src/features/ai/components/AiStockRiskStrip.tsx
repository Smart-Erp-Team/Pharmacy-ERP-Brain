import { useState } from 'react';
import { ChevronDown, ChevronUp, Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import type {
  BrainInsight,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import {
  formatBrainStockBadgeLabel,
  getBrainSeverityMeta,
} from '../../../lib/formatters/brainLabels';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';

export interface AiStockRiskStripProps {
  readonly insights: readonly BrainInsight[];
  readonly productNameMap?: ReadonlyMap<string, string>;
  readonly canApprove?: boolean;
  readonly onReviewRecommendation?: (
    recommendation: BrainUpsertReorderRuleRecommendation
  ) => void;
}

const getActiveRec = (
  insight: BrainInsight
): BrainUpsertReorderRuleRecommendation | null =>
  insight.recommendation?.recommendation_type === 'upsert_reorder_rule' &&
  insight.recommendation.status === 'active'
    ? insight.recommendation
    : null;

/** Compact collapsible AI risk strip for `StockBalancesTab` with zero extra queries. */
export function AiStockRiskStrip({
  insights,
  productNameMap,
  canApprove = false,
  onReviewRecommendation,
}: AiStockRiskStripProps) {
  const [expanded, setExpanded] = useState(false);
  if (insights.length === 0) return null;

  const urgent = insights.filter((item) => item.severity === 'high').length;
  const watch = insights.filter((item) => item.severity === 'medium').length;
  const topRec = insights.map(getActiveRec).find((rec) => rec !== null) ?? null;
  const parts = [
    ...(urgent > 0 ? [`${urgent} urgent`] : []),
    ...(watch > 0 ? [`${watch} watch`] : []),
  ];
  const summary = parts.length
    ? `AI stock alerts: ${parts.join(', ')}`
    : `AI stock alerts: ${insights.length} flagged`;
  const ToggleIcon = expanded ? ChevronUp : ChevronDown;

  return (
    <section
      aria-label="AI stock risk alerts"
      className="border-border border-l-ai bg-surface flex flex-col gap-2.5 rounded-lg border border-l-[3px] px-4 py-3 shadow-xs"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2.5">
          <span className="bg-ai-soft text-ai flex h-7 w-7 shrink-0 items-center justify-center rounded-md">
            <Sparkles className="h-3.5 w-3.5" aria-hidden="true" />
          </span>
          <span className="text-body-sm text-text font-semibold tabular-nums">
            {summary}
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {topRec && canApprove && onReviewRecommendation ? (
            <Button
              variant="secondary"
              size="xs"
              onClick={() => onReviewRecommendation(topRec)}
            >
              Review Top Suggestion
            </Button>
          ) : null}
          <Button
            variant="ghost"
            size="xs"
            aria-expanded={expanded}
            onClick={() => setExpanded((prev) => !prev)}
          >
            {expanded ? 'Hide details' : `Show details (${insights.length})`}
            <ToggleIcon className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
        </div>
      </div>

      {expanded ? (
        <ul className="border-border divide-border flex flex-col divide-y border-t pt-1">
          {insights.map((insight) => {
            const sev = getBrainSeverityMeta(insight.severity);
            const rec = getActiveRec(insight);
            const name =
              productNameMap?.get(insight.entity_id) ??
              formatFallbackEntityLabel('product', insight.entity_id).label;
            return (
              <li
                key={insight.id}
                className="flex flex-wrap items-center justify-between gap-2 py-2"
              >
                <div className="flex min-w-0 flex-wrap items-center gap-1.5">
                  <Badge variant={sev.variant} dot>
                    {sev.label}
                  </Badge>
                  <span
                    className="text-body-sm text-text truncate font-medium"
                    title={name}
                  >
                    {name}
                  </span>
                  <Badge variant="ai">
                    {formatBrainStockBadgeLabel(insight)}
                  </Badge>
                </div>
                {rec && canApprove && onReviewRecommendation ? (
                  <Button
                    variant="ghost"
                    size="xs"
                    onClick={() => onReviewRecommendation(rec)}
                  >
                    Review
                  </Button>
                ) : null}
              </li>
            );
          })}
        </ul>
      ) : null}
    </section>
  );
}
