import { utcDayBoundary } from '../dateUtils';
import { z } from 'zod';

const calendarDay = z.string().date();
const timestamp = z
  .string()
  .datetime({ offset: true })
  .regex(/T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/);

export function isSalesTimestamp(value: string): boolean {
  return (
    timestamp.safeParse(value).success && Number.isFinite(Date.parse(value))
  );
}

export function salesDateRange(from?: string, to?: string) {
  function boundary(raw: string | undefined, end: boolean) {
    const value = raw?.trim();
    if (!value) return undefined;
    if (calendarDay.safeParse(value).success) {
      return utcDayBoundary(value, end);
    }
    if (isSalesTimestamp(value)) return value;
    throw new Error('Choose a valid UTC date or a timestamp with a time zone.');
  }

  const fromDate = boundary(from, false);
  const toDate = boundary(to, true);
  return {
    ...(fromDate ? { from_date: fromDate } : {}),
    ...(toDate ? { to_date: toDate } : {}),
  };
}
// CurrentUserDto omits the organization's zone. Use the provisioning default
// for advisory boundaries only. The server validates every return.
export const DEFAULT_ORG_TIME_ZONE = 'Africa/Cairo';
export const RETURN_WINDOW_DAYS = 14;
const dayFormatters = new Map<string, Intl.DateTimeFormat>();

function getDayFormatter(
  locale: 'en-US' | 'sv-SE',
  timeZone: string
): Intl.DateTimeFormat {
  const key = `${locale}:${timeZone}`;
  let formatter = dayFormatters.get(key);
  if (!formatter) {
    formatter = new Intl.DateTimeFormat(locale, {
      timeZone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
    });
    dayFormatters.set(key, formatter);
  }
  return formatter;
}

export function toOrgBusinessDate(
  date: Date | string,
  timeZone = DEFAULT_ORG_TIME_ZONE
): string {
  const parsed = typeof date === 'string' ? new Date(date) : date;
  const parts = getDayFormatter('en-US', timeZone).formatToParts(parsed);

  const year = parts.find((part) => part.type === 'year')?.value ?? '1970';
  const month = parts.find((part) => part.type === 'month')?.value ?? '01';
  const day = parts.find((part) => part.type === 'day')?.value ?? '01';
  return `${year}-${month}-${day}`;
}

// Locate the first instant belonging to a calendar day, including DST days
// where the local clock skips 00:00 or repeats an hour.
export function businessDayStart(
  day: string,
  offsetDays = 0,
  timeZone = DEFAULT_ORG_TIME_ZONE
): string {
  const target = new Date(day + 'T00:00:00Z');
  target.setUTCDate(target.getUTCDate() + offsetDays);
  const iso = target.toISOString().slice(0, 10);
  const formatter = getDayFormatter('sv-SE', timeZone);
  const midnight = target.getTime() / 60000;
  let low = midnight - 1440,
    high = midnight + 1440;
  while (low < high) {
    const mid = Math.floor((low + high) / 2);
    if (formatter.format(mid * 60000) < iso) low = mid + 1;
    else high = mid;
  }
  return new Date(low * 60000).toISOString();
}
