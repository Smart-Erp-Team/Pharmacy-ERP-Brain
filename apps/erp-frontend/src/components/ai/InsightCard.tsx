import { Clock, Sparkles } from 'lucide-react';
import { Badge, type BadgeVariant } from '../ui/Badge';
import { Card, CardHeader } from '../ui/Card';

export type InsightSeverity = 'low' | 'medium' | 'high' | 'unassessed';

export interface InsightCardProps {
  title: string;
  description: string;
  severity: InsightSeverity;
  /** Confidence score as a 0–1 fraction (e.g. 0.85) or 0–100 percentage. */
  confidence?: number;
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
      return { label: 'Low', variant: 'success' };
    case 'unassessed':
      return { label: 'Unassessed', variant: 'neutral' };
    default: {
      const exhaustiveCheck: never = severity;
      return exhaustiveCheck;
    }
  }
}

function formatConfidencePercentage(
  confidence: number | undefined
): string | null {
  if (
    confidence === undefined ||
    !Number.isFinite(confidence) ||
    confidence < 0
  ) {
    return null;
  }
  const percentage = confidence <= 1 ? confidence * 100 : confidence;
  const clamped = Math.min(100, Math.max(0, Math.round(percentage)));
  return `${clamped}%`;
}

function formatGeneratedTimestamp(
  value: string | undefined
): { label: string; isoDateTime: string | null } | null {
  const trimmed = value?.trim();
  if (!trimmed) {
    return null;
  }

  const parsedDate = new Date(trimmed);
  if (Number.isNaN(parsedDate.getTime())) {
    return { label: trimmed, isoDateTime: null };
  }

  return {
    label: new Intl.DateTimeFormat('en-US', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(parsedDate),
    isoDateTime: parsedDate.toISOString(),
  };
}

/**
 * Presentational AI insight card (DESIGN.md §4 and §7).
 * Displays an AI-generated signal with severity, optional confidence percentage,
 * and optional generation timestamp without inventing missing telemetry.
 */
export function InsightCard({
  title,
  description,
  severity,
  confidence,
  generatedAt,
  className = '',
}: InsightCardProps) {
  const severityBadge = getSeverityBadgeConfig(severity);
  const formattedConfidence = formatConfidencePercentage(confidence);
  const formattedTimestamp = formatGeneratedTimestamp(generatedAt);
  const hasMetadata =
    formattedConfidence !== null || formattedTimestamp !== null;

  return (
    <Card className={className}>
      <CardHeader
        title={title}
        action={
          <Badge variant={severityBadge.variant} dot>
            {severityBadge.label}
          </Badge>
        }
      />
      <div className="flex flex-col gap-3 p-4">
        <div className="flex items-start gap-3">
          <span
            className="bg-ai-soft text-ai mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-sm"
            aria-hidden="true"
          >
            <Sparkles className="h-4 w-4" />
          </span>
          <p className="text-body text-text-secondary leading-relaxed">
            {description}
          </p>
        </div>

        {hasMetadata ? (
          <div className="border-border text-body-sm text-text-muted flex flex-wrap items-center justify-between gap-2 border-t pt-3">
            {formattedConfidence !== null ? (
              <span>
                Confidence:{' '}
                <span className="text-text font-semibold">
                  {formattedConfidence}
                </span>
              </span>
            ) : null}
            {formattedTimestamp !== null ? (
              <span className="inline-flex items-center gap-1">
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
