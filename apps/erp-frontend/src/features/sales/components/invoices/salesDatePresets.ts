import { getTodayLocalIsoDate } from '../../../../lib/dateUtils';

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
  // Keep the UTC reporting day, capped by the same local maximum as the picker.
  const localDay = getTodayLocalIsoDate(now);
  const utcDay = formatUtcDateOnly(now);
  const today = utcDay > localDay ? localDay : utcDay;
  const anchor = new Date(today + 'T00:00:00Z');
  const year = anchor.getUTCFullYear();
  const month = anchor.getUTCMonth();
  const day = anchor.getUTCDate();

  switch (preset) {
    case 'TODAY':
      return { fromDate: today, toDate: today };
    case 'THIS_WEEK': {
      const dayOfWeek = anchor.getUTCDay();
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
