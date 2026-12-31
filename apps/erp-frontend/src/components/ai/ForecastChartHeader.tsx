import { Badge } from '../ui/Badge';
import { CardHeader } from '../ui/Card';
import type { ForecastSeasonalIndicator } from './forecastChartUtils';

export interface ForecastChartHeaderProps {
  title: string;
  description?: string;
  confidenceLabel?: string;
  modelLabel?: string;
  periodLabel?: string;
  indicators: readonly ForecastSeasonalIndicator[];
}

export function ForecastChartHeader({
  title,
  description,
  confidenceLabel,
  modelLabel,
  periodLabel,
  indicators,
}: ForecastChartHeaderProps) {
  const hasMetadata = Boolean(
    confidenceLabel || modelLabel || periodLabel || indicators.length > 0
  );

  return (
    <CardHeader
      title={title}
      description={description}
      action={
        hasMetadata ? (
          <div className="flex flex-wrap items-center justify-end gap-1.5">
            {confidenceLabel ? (
              <Badge variant="ai">{confidenceLabel}</Badge>
            ) : null}
            {modelLabel ? (
              <Badge variant="neutral">Model: {modelLabel}</Badge>
            ) : null}
            {periodLabel ? (
              <Badge variant="info" className="tabular-nums">
                Period: {periodLabel}
              </Badge>
            ) : null}
            {indicators.map((ind, index) => (
              <Badge
                key={`${ind.label}-${ind.date ?? 'global'}-${index}`}
                variant="ai"
              >
                {ind.label}
              </Badge>
            ))}
          </div>
        ) : undefined
      }
    />
  );
}
