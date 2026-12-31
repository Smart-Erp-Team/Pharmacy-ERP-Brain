import { Sparkles } from 'lucide-react';
import { useMemo, type ReactNode } from 'react';
import { Alert } from '../ui/Alert';
import { Card } from '../ui/Card';
import { EmptyState } from '../ui/EmptyState';
import { Skeleton } from '../ui/Skeleton';
import { ForecastChartCanvas } from './ForecastChartCanvas';
import { ForecastChartHeader } from './ForecastChartHeader';
import { ForecastChartLegend } from './ForecastChartLegend';
import {
  getChartAccessibleLabel,
  groupSeasonalIndicatorsByDate,
  normalizeIndicators,
  toChartPoints,
  type ForecastDataPoint,
  type ForecastSeasonalIndicator,
} from './forecastChartUtils';

export type { ForecastDataPoint, ForecastSeasonalIndicator };

export interface ForecastChartProps {
  data?: readonly ForecastDataPoint[] | null;
  title?: string;
  description?: string;
  confidenceLabel?: string;
  modelLabel?: string;
  periodLabel?: string;
  seasonalIndicators?: readonly (string | ForecastSeasonalIndicator)[];
  isLoading?: boolean;
  unavailable?: boolean;
  unavailableReason?: string;
  unavailableAction?: ReactNode;
  emptyTitle?: string;
  emptyDescription?: string;
  unitLabel?: string;
  height?: number;
  className?: string;
}

/** Spacious presentational demand forecast chart with restrained AI accent. */
export function ForecastChart({
  data,
  title = 'Sales & Demand Forecast',
  description,
  confidenceLabel,
  modelLabel,
  periodLabel,
  seasonalIndicators,
  isLoading = false,
  unavailable = false,
  unavailableReason = 'Demand forecast data is currently unavailable.',
  unavailableAction,
  emptyTitle = 'No forecast data',
  emptyDescription = 'Historical demand and forecast points are not available for this selection.',
  unitLabel,
  height = 300,
  className = '',
}: ForecastChartProps) {
  const isUnavailable = unavailable || (!isLoading && data == null);
  const indicators = useMemo(
    () => normalizeIndicators(seasonalIndicators),
    [seasonalIndicators]
  );
  const chartModel = useMemo(() => {
    if (isLoading || isUnavailable || !data || data.length === 0) {
      return null;
    }
    const points = toChartPoints(data);
    const pointDates = new Set(points.map((point) => point.date));
    const hasActual = points.some((point) => point.actual !== null);
    const hasPredicted = points.some((point) => point.predicted !== null);
    const hasBounds = points.some((point) => point.confidenceRange !== null);
    if (!hasActual && !hasPredicted && !hasBounds) {
      return null;
    }
    return {
      points,
      hasActual,
      hasPredicted,
      hasBounds,
      referenceLines: groupSeasonalIndicatorsByDate(indicators, pointDates),
      accessibleLabel: getChartAccessibleLabel(
        title,
        points,
        hasActual,
        hasPredicted,
        hasBounds,
        unitLabel
      ),
    };
  }, [data, indicators, isLoading, isUnavailable, title, unitLabel]);

  return (
    <Card
      className={`border-l-ai overflow-hidden border-l-[3px] ${className}`.trim()}
    >
      <ForecastChartHeader
        title={title}
        description={description}
        confidenceLabel={confidenceLabel}
        modelLabel={modelLabel}
        periodLabel={periodLabel}
        indicators={indicators}
      />
      <div className="flex flex-col gap-4 p-5">
        {isLoading ? (
          <div
            role="status"
            aria-label="Loading demand forecast"
            className="flex flex-col gap-3"
          >
            <Skeleton className="h-4 w-48" />
            <Skeleton className="h-64 w-full" />
          </div>
        ) : isUnavailable ? (
          <Alert variant="ai" title="Forecast unavailable">
            <div className="flex flex-col items-start gap-2.5">
              <p>{unavailableReason}</p>
              {unavailableAction}
            </div>
          </Alert>
        ) : !chartModel ? (
          <EmptyState
            title={emptyTitle}
            description={emptyDescription}
            icon={<Sparkles className="h-5 w-5" aria-hidden="true" />}
          />
        ) : (
          <>
            <ForecastChartLegend
              hasActual={chartModel.hasActual}
              hasPredicted={chartModel.hasPredicted}
              hasBounds={chartModel.hasBounds}
            />
            <ForecastChartCanvas
              points={chartModel.points}
              hasActual={chartModel.hasActual}
              hasPredicted={chartModel.hasPredicted}
              hasBounds={chartModel.hasBounds}
              referenceLines={chartModel.referenceLines}
              accessibleLabel={chartModel.accessibleLabel}
              unitLabel={unitLabel}
              height={height}
            />
          </>
        )}
      </div>
    </Card>
  );
}
