import { Sparkles } from 'lucide-react';
import {
  Area,
  CartesianGrid,
  ComposedChart,
  Line,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import { Alert } from '../ui/Alert';
import { Badge } from '../ui/Badge';
import { Card, CardHeader } from '../ui/Card';
import { EmptyState } from '../ui/EmptyState';
import { Skeleton } from '../ui/Skeleton';
import { normalizeConfidenceRange, toFiniteOrNull } from './forecastChartUtils';

export interface ForecastDataPoint {
  date: string;
  actual?: number | null;
  predicted?: number | null;
  lowerBound?: number | null;
  upperBound?: number | null;
}

export interface ForecastSeasonalIndicator {
  label: string;
  date?: string;
}

export interface ForecastChartProps {
  data?: readonly ForecastDataPoint[] | null;
  title?: string;
  description?: string;
  modelLabel?: string;
  periodLabel?: string;
  seasonalIndicators?: readonly (string | ForecastSeasonalIndicator)[];
  isLoading?: boolean;
  unavailable?: boolean;
  unavailableReason?: string;
  emptyTitle?: string;
  emptyDescription?: string;
  unitLabel?: string;
  height?: number;
  className?: string;
}

interface ChartPoint {
  date: string;
  actual: number | null;
  predicted: number | null;
  confidenceRange: [number, number] | null;
}

function toChartPoints(data: readonly ForecastDataPoint[]): ChartPoint[] {
  return data.map((point) => {
    return {
      date: point.date,
      actual: toFiniteOrNull(point.actual),
      predicted: toFiniteOrNull(point.predicted),
      confidenceRange: normalizeConfidenceRange(
        point.lowerBound,
        point.upperBound
      ),
    };
  });
}

function getChartAccessibleLabel(
  title: string,
  points: readonly ChartPoint[],
  hasActual: boolean,
  hasPredicted: boolean,
  hasBounds: boolean,
  unitLabel: string | undefined
): string {
  const summarizeRange = (values: readonly number[]): string => {
    const first = values[0];
    let minimum = first;
    let maximum = first;

    for (const value of values.slice(1)) {
      minimum = Math.min(minimum, value);
      maximum = Math.max(maximum, value);
    }

    return minimum === maximum ? `${minimum}` : `${minimum} to ${maximum}`;
  };
  const actualValues = points.flatMap((point) =>
    point.actual === null ? [] : [point.actual]
  );
  const predictedValues = points.flatMap((point) =>
    point.predicted === null ? [] : [point.predicted]
  );
  const confidenceValues = points.flatMap(
    (point) => point.confidenceRange ?? []
  );
  const seriesLabels = [
    hasActual
      ? `Actual demand ranges from ${summarizeRange(actualValues)}`
      : null,
    hasPredicted
      ? `Predicted demand ranges from ${summarizeRange(predictedValues)}`
      : null,
    hasBounds
      ? `Confidence band ranges from ${summarizeRange(confidenceValues)}`
      : null,
  ].filter((label): label is string => label !== null);
  const dates = points.map((point) => point.date).filter(Boolean);
  const dateSummary = dates.length
    ? ` Dates from ${dates[0]} through ${dates[dates.length - 1]}.`
    : '';
  const unitSummary = unitLabel ? ` Unit: ${unitLabel}.` : '';

  return `${title}. ${seriesLabels.join(', ')}.${dateSummary}${unitSummary}`;
}

function normalizeIndicators(
  indicators: readonly (string | ForecastSeasonalIndicator)[] | undefined
): ForecastSeasonalIndicator[] {
  if (!indicators) {
    return [];
  }
  return indicators
    .map((item) => (typeof item === 'string' ? { label: item } : item))
    .filter((item) => item.label.trim().length > 0);
}

/**
 * Presentational demand forecast chart (DESIGN.md §4, §5.5, §7, §8).
 * Renders historical actual demand, predicted demand, optional confidence
 * bounds, and optional seasonal indicators without inventing missing values.
 */
export function ForecastChart({
  data,
  title = 'Sales & Demand Forecast',
  description,
  modelLabel,
  periodLabel,
  seasonalIndicators,
  isLoading = false,
  unavailable = false,
  unavailableReason = 'Forecast telemetry is currently unavailable.',
  emptyTitle = 'No forecast data',
  emptyDescription = 'Historical demand and forecast points are not available for this selection.',
  unitLabel,
  height = 260,
  className = '',
}: ForecastChartProps) {
  const indicators = normalizeIndicators(seasonalIndicators);
  const points = data ? toChartPoints(data) : [];
  const pointDates = new Set(points.map((p) => p.date));
  const hasActual = points.some((p) => p.actual !== null);
  const hasPredicted = points.some((p) => p.predicted !== null);
  const hasBounds = points.some((p) => p.confidenceRange !== null);
  const hasAnySeriesValue = hasActual || hasPredicted || hasBounds;
  const isUnavailable = unavailable || (!isLoading && data == null);
  const chartAccessibleLabel = getChartAccessibleLabel(
    title,
    points,
    hasActual,
    hasPredicted,
    hasBounds,
    unitLabel
  );

  return (
    <Card className={className}>
      <CardHeader
        title={title}
        description={description}
        action={
          modelLabel || periodLabel || indicators.length > 0 ? (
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
      <div className="flex flex-col gap-4 p-4">
        {isLoading ? (
          <div
            role="status"
            aria-label="Loading demand forecast"
            className="flex flex-col gap-3"
          >
            <Skeleton className="h-4 w-48" />
            <Skeleton className="h-56 w-full" />
          </div>
        ) : isUnavailable ? (
          <Alert variant="ai" title="Forecast unavailable">
            {unavailableReason}
          </Alert>
        ) : !hasAnySeriesValue ? (
          <EmptyState
            title={emptyTitle}
            description={emptyDescription}
            icon={<Sparkles className="h-5 w-5" aria-hidden="true" />}
          />
        ) : (
          <>
            <ul
              aria-label="Forecast chart legend"
              className="flex flex-wrap items-center gap-6"
            >
              {hasActual ? (
                <li className="text-body-sm text-text-secondary inline-flex items-center gap-2 font-medium">
                  <span
                    className="bg-primary inline-block h-0.5 w-5"
                    aria-hidden="true"
                  />
                  Actual demand
                </li>
              ) : null}
              {hasPredicted ? (
                <li className="text-body-sm text-text-secondary inline-flex items-center gap-2 font-medium">
                  <span
                    className="border-ai inline-block h-0.5 w-5 border-t-2 border-dashed"
                    aria-hidden="true"
                  />
                  Predicted demand
                </li>
              ) : null}
              {hasBounds ? (
                <li className="text-body-sm text-text-secondary inline-flex items-center gap-2 font-medium">
                  <span
                    className="bg-ai-soft border-ai/40 inline-block h-3 w-5 rounded-sm border"
                    aria-hidden="true"
                  />
                  Confidence band
                </li>
              ) : null}
            </ul>
            <div
              role="img"
              aria-label={chartAccessibleLabel}
              className="w-full min-w-0"
            >
              <ResponsiveContainer
                width="100%"
                height={height}
                initialDimension={{ width: 640, height }}
              >
                <ComposedChart
                  data={points}
                  accessibilityLayer={false}
                  margin={{ top: 8, right: 12, bottom: 4, left: 0 }}
                >
                  <CartesianGrid
                    stroke="var(--color-border)"
                    strokeDasharray="3 3"
                  />
                  <XAxis dataKey="date" tick={{ fontSize: 10 }} />
                  <YAxis
                    tick={{ fontSize: 10 }}
                    label={
                      unitLabel
                        ? {
                            value: unitLabel,
                            angle: -90,
                            position: 'insideLeft',
                            style: { fontSize: 10 },
                          }
                        : undefined
                    }
                  />
                  <Tooltip />
                  {hasBounds ? (
                    <Area
                      type="monotone"
                      dataKey="confidenceRange"
                      name="Confidence band"
                      fill="var(--color-ai)"
                      fillOpacity={0.14}
                      stroke="none"
                      connectNulls={false}
                      isAnimationActive={false}
                    />
                  ) : null}
                  {hasActual ? (
                    <Line
                      type="monotone"
                      dataKey="actual"
                      name="Actual demand"
                      stroke="var(--color-primary)"
                      strokeWidth={2}
                      dot={{ r: 3 }}
                      connectNulls={false}
                      isAnimationActive={false}
                    />
                  ) : null}
                  {hasPredicted ? (
                    <Line
                      type="monotone"
                      dataKey="predicted"
                      name="Predicted demand"
                      stroke="var(--color-ai)"
                      strokeWidth={2}
                      strokeDasharray="5 4"
                      dot={{ r: 3 }}
                      connectNulls={false}
                      isAnimationActive={false}
                    />
                  ) : null}
                  {indicators.map((ind, index) =>
                    ind.date && pointDates.has(ind.date) ? (
                      <ReferenceLine
                        key={`ref-${ind.label}-${ind.date}-${index}`}
                        x={ind.date}
                        stroke="var(--color-ai)"
                        strokeDasharray="3 3"
                        label={{ value: ind.label, fontSize: 10 }}
                      />
                    ) : null
                  )}
                </ComposedChart>
              </ResponsiveContainer>
            </div>
          </>
        )}
      </div>
    </Card>
  );
}
