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
          margin={{ top: 8, right: 12, bottom: 4, left: 0 }}
        >
          <CartesianGrid stroke="var(--color-border)" strokeDasharray="3 3" />
          <XAxis
            dataKey="date"
            minTickGap={24}
            tickFormatter={formatChartDateTick}
            tick={{ fontSize: 10 }}
          />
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
          <Tooltip content={<ForecastChartTooltip unitLabel={unitLabel} />} />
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
          {referenceLines.map((line) => (
            <ReferenceLine
              key={`ref-${line.date}`}
              x={line.date}
              stroke="var(--color-ai)"
              strokeDasharray="3 3"
              label={{ value: line.label, fontSize: 10 }}
            />
          ))}
        </ComposedChart>
      </ResponsiveContainer>
    </div>
  );
}
