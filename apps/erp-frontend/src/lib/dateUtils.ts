const UTC_TIMESTAMP_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  year: 'numeric',
  month: 'short',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hour12: false,
});

const LOCAL_TIMESTAMP_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  year: 'numeric',
  month: 'short',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

const ISO_DATE_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  year: 'numeric',
  month: 'short',
  day: '2-digit',
  timeZone: 'UTC',
});

const SHORT_ISO_DATE_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  month: 'short',
  day: '2-digit',
  timeZone: 'UTC',
});

const ISO_DATE_PREFIX = /^(\d{4})-(\d{2})-(\d{2})(?:$|T)/;

function parseIsoCalendarDateUtc(
  value: string | null | undefined
): Date | null {
  const trimmed = value?.trim();
  if (!trimmed) return null;
  const match = ISO_DATE_PREFIX.exec(trimmed);
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const date = new Date(Date.UTC(year, month - 1, day));
  if (
    date.getUTCFullYear() !== year ||
    date.getUTCMonth() !== month - 1 ||
    date.getUTCDate() !== day
  ) {
    return null;
  }
  return date;
}

// Unified UTC display formatter using a single module-level Intl instance.
export function formatUtcTimestamp(
  value: string | null | undefined,
  fallback = 'Unavailable'
): string {
  if (!value || !value.trim()) {
    return fallback;
  }
  const ms = Date.parse(value);
  if (Number.isNaN(ms)) {
    return fallback;
  }
  return `${UTC_TIMESTAMP_FORMATTER.format(new Date(ms))} UTC`;
}

// Unified local timestamp formatter (24-hour, en-GB, no UTC suffix).
export function formatLocalTimestamp(
  value: string | null | undefined,
  fallback = 'Unavailable'
): string {
  if (!value || !value.trim()) {
    return fallback;
  }
  const ms = Date.parse(value);
  if (Number.isNaN(ms)) {
    return fallback;
  }
  return LOCAL_TIMESTAMP_FORMATTER.format(new Date(ms));
}

// Formats a YYYY-MM-DD (or ISO timestamp prefix) in UTC with zero local-timezone day shift.
export function formatIsoDate(
  value: string | null | undefined,
  fallback = 'Unavailable'
): string {
  const date = parseIsoCalendarDateUtc(value);
  return date ? ISO_DATE_FORMATTER.format(date) : fallback;
}

// Short calendar date formatter (e.g. "12 Apr") for chart axis ticks.
export function formatShortIsoDate(
  value: string | null | undefined,
  fallback = '—'
): string {
  const date = parseIsoCalendarDateUtc(value);
  return date ? SHORT_ISO_DATE_FORMATTER.format(date) : fallback;
}

// Device calendar limits only. The server's business day still governs POS and returns.
export function getTodayLocalIsoDate(now: Date = new Date()): string {
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

// Both query contracts use inclusive timestamps. PostgreSQL stores microseconds.
export function utcDayBoundary(day: string, end: boolean): string {
  return day + (end ? 'T23:59:59.999999Z' : 'T00:00:00Z');
}

export function historyDateFields(
  from: string,
  to: string,
  onFrom: (date: string) => void,
  onTo: (date: string) => void
) {
  const today = getTodayLocalIsoDate();
  // Filters apply immediately, so also guard typed dates outside native picker limits.
  function field(
    value: string,
    update: (date: string) => void,
    max: string,
    min?: string
  ) {
    return {
      value,
      min,
      max,
      onChange: ({ target }: { target: HTMLInputElement }) => {
        if (target.validity.valid) update(target.value);
      },
    };
  }
  return {
    from: field(from, onFrom, to && to < today ? to : today),
    to: field(to, onTo, today, from || undefined),
  };
}
