import { ArrowRight, Sparkles } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import type {
  BrainInsight,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import {
  buildForecastDeepLink,
  formatBrainInsightSummary,
  getBrainSeverityMeta,
} from '../../../lib/formatters/brainLabels';

export interface StockBalanceAiDetailProps {
  readonly insight: BrainInsight;
  readonly baseUomCode?: string;
  readonly productsPath?: string;
  readonly canApprove?: boolean;
  readonly onReviewRecommendation?: (
    recommendation: BrainUpsertReorderRuleRecommendation
  ) => void;
}

/**
 * Compact expanded AI risk note for `StockBalanceProductRow`.
 * Renders plain explanation + `"Review Reorder Suggestion"` action button.
 */
export function StockBalanceAiDetail({
  insight,
  baseUomCode,
  productsPath,
  canApprove = false,
  onReviewRecommendation,
}: StockBalanceAiDetailProps) {
  const severity = getBrainSeverityMeta(insight.severity);
  const activeRec =
    insight.recommendation?.recommendation_type === 'upsert_reorder_rule' &&
    insight.recommendation.status === 'active'
      ? insight.recommendation
      : null;
  const forecastHref = productsPath
    ? buildForecastDeepLink(productsPath, insight.entity_id, insight.branch_id)
    : null;

  return (
    <div className="border-ai/25 bg-ai-soft/60 mb-3 flex flex-wrap items-center justify-between gap-2.5 rounded-md border px-3 py-2">
      <div className="flex min-w-0 flex-wrap items-center gap-2">
        <Sparkles className="text-ai h-4 w-4 shrink-0" aria-hidden="true" />
        <Badge variant={severity.variant} dot>
          {severity.label}
        </Badge>
        <p className="text-body-sm text-text">
          {formatBrainInsightSummary(insight, baseUomCode)}
        </p>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        {activeRec && canApprove && onReviewRecommendation ? (
          <Button
            variant="secondary"
            size="xs"
            onClick={() => onReviewRecommendation(activeRec)}
          >
            Review Reorder Suggestion
          </Button>
        ) : null}
        {forecastHref ? (
          <Link
            to={forecastHref}
            className={buttonVariants({ variant: 'ghost', size: 'xs' })}
          >
            View Demand Forecast
            <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
          </Link>
        ) : null}
      </div>
    </div>
  );
}
