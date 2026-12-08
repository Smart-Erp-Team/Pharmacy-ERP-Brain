export type SalesDatePresetId =
  'TODAY' | 'THIS_WEEK' | 'THIS_MONTH' | 'ALL_TIME' | 'CUSTOM';

export type FixedSalesDatePresetId = Exclude<SalesDatePresetId, 'CUSTOM'>;

export interface SalesDatePresetOption {
  readonly id: SalesDatePresetId;
  readonly label: string;
}

export interface SalesDateRangeValues {
  readonly fromDate: string;
  readonly toDate: string;
}

export const SALES_DATE_PRESET_OPTIONS: readonly SalesDatePresetOption[] = [
  { id: 'TODAY', label: 'Today' },
  { id: 'THIS_WEEK', label: 'This Week' },
  { id: 'THIS_MONTH', label: 'This Month' },
  { id: 'ALL_TIME', label: 'All Time' },
  { id: 'CUSTOM', label: 'Custom Date Range' },
] as const;

export function formatUtcDateOnly(date: Date): string {
  return date.toISOString().slice(0, 10);
}

/**
 * Computes UTC calendar date bounds (`YYYY-MM-DD`) consistent with
 * `src/lib/api/salesDateRange.ts` for each quick preset.
 */
export function resolveSalesDatePresetRange(
  preset: FixedSalesDatePresetId,
  now: Date = new Date()
): SalesDateRangeValues {
  const year = now.getUTCFullYear();
  const month = now.getUTCMonth();
  const day = now.getUTCDate();
  const today = formatUtcDateOnly(new Date(Date.UTC(year, month, day)));

  switch (preset) {
    case 'TODAY':
      return { fromDate: today, toDate: today };
    case 'THIS_WEEK': {
      const dayOfWeek = now.getUTCDay();
      const daysSinceMonday = dayOfWeek === 0 ? 6 : dayOfWeek - 1;
      const weekStart = formatUtcDateOnly(
        new Date(Date.UTC(year, month, day - daysSinceMonday))
      );
      return { fromDate: weekStart, toDate: today };
    }
    case 'THIS_MONTH': {
      const monthStart = formatUtcDateOnly(new Date(Date.UTC(year, month, 1)));
      return { fromDate: monthStart, toDate: today };
    }
    case 'ALL_TIME':
      return { fromDate: '', toDate: '' };
    default: {
      const exhaustive: never = preset;
      return exhaustive;
    }
  }
}
