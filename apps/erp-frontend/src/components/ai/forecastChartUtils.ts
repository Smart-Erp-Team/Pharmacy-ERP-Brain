import { formatIsoDate, formatShortIsoDate } from '../../lib/dateUtils';
import { formatNumericDisplay } from '../../lib/formatCurrencyAmount';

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

export interface ChartPoint {
  date: string;
  actual: number | null;
  predicted: number | null;
  confidenceRange: [number, number] | null;
}

export interface GroupedSeasonalIndicator {
  date: string;
  label: string;
}

export function toFiniteOrNull(
  value: number | null | undefined
): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

export function normalizeConfidenceRange(
  lowerBound: number | null | undefined,
  upperBound: number | null | undefined
): [number, number] | null {
  const lower = toFiniteOrNull(lowerBound);
  const upper = toFiniteOrNull(upperBound);

  return lower !== null && upper !== null
    ? [Math.min(lower, upper), Math.max(lower, upper)]
    : null;
}

export function formatForecastValue(
  value: number | null | undefined,
  unitLabel?: string
): string {
  const formatted = formatNumericDisplay(value, {
    minDecimals: 0,
    maxDecimals: 2,
    fallback: '—',
  });
  if (formatted === '—') {
    return formatted;
  }
  return unitLabel ? `${formatted} ${unitLabel}` : formatted;
}

export function formatChartDateTick(value: string): string {
  const trimmed = value.trim();
  if (/^\d{4}-\d{2}-\d{2}$/.test(trimmed)) {
    return formatShortIsoDate(trimmed, trimmed);
  }
  return trimmed.length > 12 ? `${trimmed.slice(0, 11)}…` : trimmed;
}

export function formatChartTooltipDate(label: string | number): string {
  const text = String(label).trim();
  if (/^\d{4}-\d{2}-\d{2}(?:$|T)/.test(text)) {
    return formatIsoDate(text, text);
  }
  return text;
}

export function toChartPoints(
  data: readonly ForecastDataPoint[]
): ChartPoint[] {
  return data.map((point) => ({
    date: point.date,
    actual: toFiniteOrNull(point.actual),
    predicted: toFiniteOrNull(point.predicted),
    confidenceRange: normalizeConfidenceRange(
      point.lowerBound,
      point.upperBound
    ),
  }));
}

export function normalizeIndicators(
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
 * Joins multiple seasonal indicator labels targeting the same X-axis date so
 * Recharts ReferenceLine labels never paint directly over one another.
 */
export function groupSeasonalIndicatorsByDate(
  indicators: readonly ForecastSeasonalIndicator[],
  pointDates: ReadonlySet<string>
): GroupedSeasonalIndicator[] {
  const labelsByDate = new Map<string, string[]>();
  for (const indicator of indicators) {
    const date = indicator.date?.trim();
    if (!date || !pointDates.has(date)) {
      continue;
    }
    const existing = labelsByDate.get(date);
    if (existing) {
      if (!existing.includes(indicator.label)) {
        existing.push(indicator.label);
      }
    } else {
      labelsByDate.set(date, [indicator.label]);
    }
  }
  return Array.from(labelsByDate.entries(), ([date, labels]) => ({
    date,
    label: labels.join(' · '),
  }));
}

function summarizeRange(values: readonly number[]): string {
  const first = values[0];
  let minimum = first;
  let maximum = first;

  for (const value of values.slice(1)) {
    minimum = Math.min(minimum, value);
    maximum = Math.max(maximum, value);
  }

  return minimum === maximum ? `${minimum}` : `${minimum} to ${maximum}`;
}

export function getChartAccessibleLabel(
  title: string,
  points: readonly ChartPoint[],
  hasActual: boolean,
  hasPredicted: boolean,
  hasBounds: boolean,
  unitLabel: string | undefined
): string {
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
