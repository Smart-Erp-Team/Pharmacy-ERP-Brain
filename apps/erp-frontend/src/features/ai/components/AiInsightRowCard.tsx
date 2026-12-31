import { ArrowRight } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import type {
  BrainInsight,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import { useProductLookupQuery } from '../../../lib/api/catalogLookup';
import {
  buildForecastDeepLink,
  formatBrainInsightSummary,
  formatLocalTimestamp,
  getBrainInsightTypeLabel,
  getBrainSeverityMeta,
} from '../../../lib/formatters/brainLabels';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import type { Product } from '../../../types/api';

export interface AiInsightRowCardProps {
  readonly insight: BrainInsight;
  readonly knownProduct?: Product | null;
  readonly allowLookupFallback?: boolean;
  readonly branchNameMap?: ReadonlyMap<string, string>;
  readonly productsPath?: string;
  readonly canApprove?: boolean;
  readonly isPlaceholderData?: boolean;
  readonly flush?: boolean;
  readonly onReviewRecommendation?: (
    recommendation: BrainUpsertReorderRuleRecommendation,
    product: Product | null,
    branchLabel: string | null
  ) => void;
}

/**
 * Crisp single-alert row composing `Badge` + `Button` directly.
 * Renders `"Low Stock Forecast"` strictly as non-link text.
 */
export function AiInsightRowCard({
  insight,
  knownProduct,
  allowLookupFallback = true,
  branchNameMap,
  productsPath,
  canApprove = false,
  isPlaceholderData = false,
  flush = false,
  onReviewRecommendation,
}: AiInsightRowCardProps) {
  const productQuery = useProductLookupQuery(insight.entity_id, {
    enabled: allowLookupFallback && !knownProduct,
  });
  const product = knownProduct ?? productQuery.data ?? null;
  const fallback = formatFallbackEntityLabel('product', insight.entity_id);
  const branchLabel = branchNameMap?.get(insight.branch_id) ?? null;
  const severity = getBrainSeverityMeta(insight.severity);
  const isStale =
    insight.freshness === 'stale' ||
    insight.unavailable_reasons.includes('DATA_STALE');
  const activeRec =
    insight.recommendation?.recommendation_type === 'upsert_reorder_rule' &&
    insight.recommendation.status === 'active'
      ? insight.recommendation
      : null;
  const forecastHref = productsPath
    ? buildForecastDeepLink(productsPath, insight.entity_id, insight.branch_id)
    : null;

  const containerClass = flush
    ? 'bg-surface hover:bg-background/50 flex flex-col gap-2 px-5 py-3.5 transition-colors duration-150'
    : 'border-border bg-surface hover:border-border-strong flex flex-col gap-2 rounded-md border px-4 py-3.5 transition-colors duration-150';

  return (
    <article className={containerClass}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <Badge variant={severity.variant} dot>
            {severity.label}
          </Badge>
          <span
            className="text-body-sm text-text truncate font-semibold"
            title={product?.name ?? fallback.title}
          >
            {product?.name ?? fallback.label}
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
        <div className="flex flex-wrap items-center gap-1.5">
          <Badge variant="ai">
            {getBrainInsightTypeLabel(insight.insight_type)}
          </Badge>
          {isStale ? <Badge variant="warning">Older data</Badge> : null}
        </div>
      </div>

      <p
        className="text-body-sm text-text-secondary leading-relaxed tabular-nums"
        title={formatLocalTimestamp(insight.data_as_of)}
      >
        {formatBrainInsightSummary(insight, product?.base_uom_code)}
      </p>

      {activeRec || forecastHref ? (
        <div className="flex flex-wrap items-center gap-2 pt-0.5">
          {activeRec && canApprove && onReviewRecommendation ? (
            <Button
              variant="secondary"
              size="xs"
              disabled={isPlaceholderData}
              onClick={() =>
                onReviewRecommendation(activeRec, product, branchLabel)
              }
            >
              Review Suggested Reorder Level
            </Button>
          ) : null}
          {forecastHref &&
            (isPlaceholderData ? (
              <Button variant="ghost" size="xs" disabled>
                View Demand Forecast
                <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
              </Button>
            ) : (
              <Link
                to={forecastHref}
                className={buttonVariants({ variant: 'ghost', size: 'xs' })}
              >
                View Demand Forecast
                <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
              </Link>
            ))}
        </div>
      ) : null}
    </article>
  );
}
