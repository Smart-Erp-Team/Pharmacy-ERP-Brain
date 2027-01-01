export interface ForecastChartLegendProps {
  hasActual: boolean;
  hasPredicted: boolean;
  hasBounds: boolean;
}

export function ForecastChartLegend({
  hasActual,
  hasPredicted,
  hasBounds,
}: ForecastChartLegendProps) {
  return (
    <ul
      aria-label="Forecast chart legend"
      className="border-border/70 flex flex-wrap items-center gap-x-5 gap-y-2 border-b pb-3"
    >
      {hasActual ? (
        <li className="text-caption text-text-secondary inline-flex items-center gap-2 font-medium">
          <span
            className="bg-primary inline-block h-0.5 w-5 rounded-full"
            aria-hidden="true"
          />
          Actual demand
        </li>
      ) : null}
      {hasPredicted ? (
        <li className="text-caption text-text-secondary inline-flex items-center gap-2 font-medium">
          <span
            className="border-ai inline-block h-0.5 w-5 border-t-2 border-dashed"
            aria-hidden="true"
          />
          Predicted demand
        </li>
      ) : null}
      {hasBounds ? (
        <li className="text-caption text-text-secondary inline-flex items-center gap-2 font-medium">
          <span
            className="bg-ai-soft border-ai/35 inline-block h-3 w-5 rounded-xs border"
            aria-hidden="true"
          />
          Confidence band
        </li>
      ) : null}
    </ul>
  );
}
