import {
  formatChartTooltipDate,
  formatForecastValue,
} from './forecastChartUtils';

export interface ForecastTooltipPayloadItem {
  dataKey?: string | number;
  name?: string;
  value?:
    number | readonly [number, number] | readonly number[] | string | null;
  color?: string;
}

export interface ForecastChartTooltipProps {
  active?: boolean;
  label?: string | number;
  payload?: readonly ForecastTooltipPayloadItem[];
  unitLabel?: string;
}

function isRangeTuple(
  value: ForecastTooltipPayloadItem['value']
): value is readonly [number, number] {
  return (
    Array.isArray(value) &&
    value.length === 2 &&
    typeof value[0] === 'number' &&
    typeof value[1] === 'number'
  );
}

function formatTooltipEntry(
  value: ForecastTooltipPayloadItem['value'],
  unitLabel?: string
): string {
  if (isRangeTuple(value)) {
    const low = formatForecastValue(value[0]);
    const high = formatForecastValue(value[1]);
    return unitLabel ? `${low} – ${high} ${unitLabel}` : `${low} – ${high}`;
  }
  if (typeof value === 'number') {
    return formatForecastValue(value, unitLabel);
  }
  if (typeof value === 'string' && value.trim()) {
    return value;
  }
  return 'Unavailable';
}

export function ForecastChartTooltip({
  active,
  label,
  payload,
  unitLabel,
}: ForecastChartTooltipProps) {
  if (!active || !payload || payload.length === 0) {
    return null;
  }

  return (
    <div className="border-border bg-surface text-body-sm min-w-[200px] rounded-lg border px-3.5 py-2.5 shadow-md">
      {label !== undefined && label !== '' ? (
        <p className="border-border text-text mb-2 border-b pb-1.5 font-semibold tabular-nums">
          {formatChartTooltipDate(label)}
        </p>
      ) : null}
      <dl className="flex flex-col gap-1.5">
        {payload.map((entry, index) => {
          const name = entry.name ?? String(entry.dataKey ?? `Series ${index}`);
          const swatchColor =
            entry.dataKey === 'confidenceRange'
              ? 'var(--color-ai)'
              : entry.color || 'var(--color-primary)';
          return (
            <div
              key={`${String(entry.dataKey ?? name)}-${index}`}
              className="flex items-center justify-between gap-4"
            >
              <dt className="text-caption text-text-secondary inline-flex items-center gap-2 font-medium">
                <span
                  aria-hidden="true"
                  className="inline-block h-2 w-2 shrink-0 rounded-full"
                  style={{ backgroundColor: swatchColor }}
                />
                {name}
              </dt>
              <dd className="text-caption text-text font-mono font-semibold tabular-nums">
                {formatTooltipEntry(entry.value, unitLabel)}
              </dd>
            </div>
          );
        })}
      </dl>
    </div>
  );
}
