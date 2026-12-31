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
import { ForecastChartTooltip } from './ForecastChartTooltip';
import {
  FORECAST_ACTUAL_ACTIVE_DOT,
  FORECAST_ACTUAL_DOT,
  FORECAST_AXIS_TICK,
  FORECAST_CHART_MARGIN,
  FORECAST_PREDICTED_ACTIVE_DOT,
  FORECAST_PREDICTED_DOT,
  FORECAST_TOOLTIP_CURSOR,
} from './forecastChartTheme';
import {
  formatChartDateTick,
  type ChartPoint,
  type GroupedSeasonalIndicator,
} from './forecastChartUtils';

export interface ForecastChartCanvasProps {
  points: readonly ChartPoint[];
  hasActual: boolean;
  hasPredicted: boolean;
  hasBounds: boolean;
  referenceLines: readonly GroupedSeasonalIndicator[];
  accessibleLabel: string;
  unitLabel?: string;
  height: number;
}

export function ForecastChartCanvas({
  points,
  hasActual,
  hasPredicted,
  hasBounds,
  referenceLines,
  accessibleLabel,
  unitLabel,
  height,
}: ForecastChartCanvasProps) {
  const yLabel = unitLabel
    ? {
        value: unitLabel,
        angle: -90,
        position: 'insideLeft' as const,
        style: FORECAST_AXIS_TICK,
      }
    : undefined;

  return (
    <div role="img" aria-label={accessibleLabel} className="w-full min-w-0">
      <ResponsiveContainer
        width="100%"
        height={height}
        initialDimension={{ width: 640, height }}
      >
        <ComposedChart
          data={[...points]}
          accessibilityLayer={false}
          margin={FORECAST_CHART_MARGIN}
        >
          <CartesianGrid
            stroke="var(--color-border)"
            strokeDasharray="3 3"
            vertical={false}
          />
          <XAxis
            dataKey="date"
            minTickGap={24}
            tickFormatter={formatChartDateTick}
            tick={FORECAST_AXIS_TICK}
            axisLine={{ stroke: 'var(--color-border)' }}
            tickLine={false}
          />
          <YAxis
            tick={FORECAST_AXIS_TICK}
            axisLine={false}
            tickLine={false}
            label={yLabel}
          />
          <Tooltip
            cursor={FORECAST_TOOLTIP_CURSOR}
            content={<ForecastChartTooltip unitLabel={unitLabel} />}
          />
          {hasBounds ? (
            <Area
              type="monotone"
              dataKey="confidenceRange"
              name="Confidence band"
              fill="var(--color-ai)"
              fillOpacity={0.12}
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
              dot={FORECAST_ACTUAL_DOT}
              activeDot={FORECAST_ACTUAL_ACTIVE_DOT}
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
              dot={FORECAST_PREDICTED_DOT}
              activeDot={FORECAST_PREDICTED_ACTIVE_DOT}
              connectNulls={false}
              isAnimationActive={false}
            />
          ) : null}
          {referenceLines.map((line) => (
            <ReferenceLine
              key={`ref-${line.date}`}
              x={line.date}
              stroke="var(--color-ai)"
              strokeDasharray="3 3"
              label={{
                value: line.label,
                fontSize: 10,
                fill: 'var(--color-ai)',
              }}
            />
          ))}
        </ComposedChart>
      </ResponsiveContainer>
    </div>
  );
}
