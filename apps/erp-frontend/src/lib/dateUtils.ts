const UTC_TIMESTAMP_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  year: 'numeric',
  month: 'short',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hour12: false,
});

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
