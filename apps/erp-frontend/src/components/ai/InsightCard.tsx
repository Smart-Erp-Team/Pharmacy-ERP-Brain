import { Clock, Sparkles } from 'lucide-react';
import { formatLocalTimestamp } from '../../lib/dateUtils';
import { Badge, type BadgeVariant } from '../ui/Badge';
import { Card, CardHeader } from '../ui/Card';

export type InsightSeverity = 'low' | 'medium' | 'high' | 'unassessed';
export type InsightConfidenceUnit = 'fraction' | 'percent';

export interface InsightCardProps {
  title: string;
  description: string;
  severity: InsightSeverity;
  /** Confidence value interpreted according to `confidenceUnit` (default `'fraction'`: 0..1). */
  confidence?: number;
  /** Unit for `confidence`: `'fraction'` (0..1) or `'percent'` (0..100). */
  confidenceUnit?: InsightConfidenceUnit;
  /** ISO-8601 timestamp or display string for when the insight was generated. */
  generatedAt?: string;
  className?: string;
}

function getSeverityBadgeConfig(severity: InsightSeverity): {
  label: string;
  variant: BadgeVariant;
} {
  switch (severity) {
    case 'high':
      return { label: 'High', variant: 'danger' };
    case 'medium':
      return { label: 'Medium', variant: 'warning' };
    case 'low':
      return { label: 'Low', variant: 'info' };
    case 'unassessed':
      return { label: 'Unassessed', variant: 'neutral' };
    default: {
      const exhaustiveCheck: never = severity;
      return exhaustiveCheck;
    }
  }
}

function formatConfidencePercentage(
  confidence: number | undefined,
  unit: InsightConfidenceUnit
): string | null {
  if (
    confidence === undefined ||
    !Number.isFinite(confidence) ||
    confidence < 0
  )
    return null;
  if (confidence > (unit === 'fraction' ? 1 : 100)) return null;
  return `${Math.round(unit === 'fraction' ? confidence * 100 : confidence)}%`;
}

function formatGeneratedTimestamp(
  value: string | undefined
): { label: string; isoDateTime: string | null } | null {
  const trimmed = value?.trim();
  if (!trimmed) return null;
  const parsedMs = Date.parse(trimmed);
  if (Number.isNaN(parsedMs)) return { label: trimmed, isoDateTime: null };
  return {
    label: formatLocalTimestamp(trimmed, trimmed),
    isoDateTime: new Date(parsedMs).toISOString(),
  };
}

/**
 * Presentational AI insight card with restrained `--color-ai` left accent bar,
 * severity pill, optional confidence percentage, and timestamp.
 */
export function InsightCard({
  title,
  description,
  severity,
  confidence,
  confidenceUnit = 'fraction',
  generatedAt,
  className = '',
}: InsightCardProps) {
  const severityBadge = getSeverityBadgeConfig(severity);
  const formattedConfidence = formatConfidencePercentage(
    confidence,
    confidenceUnit
  );
  const formattedTimestamp = formatGeneratedTimestamp(generatedAt);
  const hasMetadata =
    formattedConfidence !== null || formattedTimestamp !== null;

  return (
    <Card
      className={`border-l-ai overflow-hidden border-l-[3px] ${className}`.trim()}
    >
      <CardHeader
        title={title}
        action={
          <Badge variant={severityBadge.variant} dot>
            {severityBadge.label}
          </Badge>
        }
      />
      <div className="flex flex-col gap-3.5 p-5">
        <div className="flex items-start gap-3">
          <span
            className="bg-ai-soft text-ai mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md"
            aria-hidden="true"
          >
            <Sparkles className="h-4 w-4" strokeWidth={1.75} />
          </span>
          <p className="text-body-sm text-text-secondary leading-relaxed">
            {description}
          </p>
        </div>

        {hasMetadata ? (
          <div className="border-border text-caption text-text-muted flex flex-wrap items-center justify-between gap-2 border-t pt-3 tabular-nums">
            {formattedConfidence !== null ? (
              <span>
                Confidence:{' '}
                <span className="text-text font-semibold">
                  {formattedConfidence}
                </span>
              </span>
            ) : null}
            {formattedTimestamp !== null ? (
              <span className="inline-flex items-center gap-1.5">
                <Clock className="h-3.5 w-3.5" aria-hidden="true" />
                <span>
                  Generated:{' '}
                  {formattedTimestamp.isoDateTime ? (
                    <time dateTime={formattedTimestamp.isoDateTime}>
                      {formattedTimestamp.label}
                    </time>
                  ) : (
                    formattedTimestamp.label
                  )}
                </span>
              </span>
            ) : null}
          </div>
        ) : null}
      </div>
    </Card>
  );
}
