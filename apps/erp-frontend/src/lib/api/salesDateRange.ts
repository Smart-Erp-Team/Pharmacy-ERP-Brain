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
      // The backend uses inclusive bounds and PostgreSQL timestamps retain microseconds.
      return value + (end ? 'T23:59:59.999999Z' : 'T00:00:00Z');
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
