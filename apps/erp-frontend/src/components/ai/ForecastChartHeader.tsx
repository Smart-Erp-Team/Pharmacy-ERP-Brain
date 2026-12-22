import { Badge } from '../ui/Badge';
import { CardHeader } from '../ui/Card';
import type { ForecastSeasonalIndicator } from './forecastChartUtils';

export interface ForecastChartHeaderProps {
  title: string;
  description?: string;
  modelLabel?: string;
  periodLabel?: string;
  indicators: readonly ForecastSeasonalIndicator[];
}

export function ForecastChartHeader({
  title,
  description,
  modelLabel,
  periodLabel,
  indicators,
}: ForecastChartHeaderProps) {
  const hasMetadata = Boolean(
    modelLabel || periodLabel || indicators.length > 0
  );

  return (
    <CardHeader
      title={title}
      description={description}
      action={
        hasMetadata ? (
          <div className="flex flex-wrap items-center justify-end gap-2">
            {modelLabel ? (
              <Badge variant="neutral">Model: {modelLabel}</Badge>
            ) : null}
            {periodLabel ? (
              <Badge variant="info">Period: {periodLabel}</Badge>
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
