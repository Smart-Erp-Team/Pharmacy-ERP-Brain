import { describe, expect, it } from 'vitest';
import {
  formatIsoDate,
  formatLocalTimestamp,
  formatShortIsoDate,
  formatUtcTimestamp,
  getTodayLocalIsoDate,
  utcDayBoundary,
} from './dateUtils';
import {
  formatBranchLabel,
  formatNumericDisplay,
  formatQuantity,
} from './formatCurrencyAmount';

describe('dateUtils', () => {
  it('formats ISO timestamps deterministically in UTC', () => {
    expect(formatUtcTimestamp('2026-12-07T18:05:00+00:00')).toBe(
      '07 Dec 2026, 18:05 UTC'
    );
    expect(formatUtcTimestamp('2026-12-07T20:05:00+02:00')).toBe(
      '07 Dec 2026, 18:05 UTC'
    );
  });

  it('returns fallback for empty or invalid timestamps', () => {
    expect(formatUtcTimestamp(null)).toBe('Unavailable');
    expect(formatUtcTimestamp(undefined)).toBe('Unavailable');
    expect(formatUtcTimestamp('   ')).toBe('Unavailable');
    expect(formatUtcTimestamp('invalid-date', '—')).toBe('—');
  });

  it('computes UTC day boundaries and local ISO dates', () => {
    expect(utcDayBoundary('2026-12-07', false)).toBe('2026-12-07T00:00:00Z');
    expect(utcDayBoundary('2026-12-07', true)).toBe(
      '2026-12-07T23:59:59.999999Z'
    );
    expect(getTodayLocalIsoDate(new Date(2026, 11, 7))).toBe('2026-12-07');
  });

  it('formats calendar ISO dates in UTC without day shift and local timestamps without UTC suffix', () => {
    expect(formatIsoDate('2026-04-12')).toBe('12 Apr 2026');
    expect(formatIsoDate('2026-04-12T23:59:59Z')).toBe('12 Apr 2026');
    expect(formatIsoDate('2026-02-30')).toBe('Unavailable');
    expect(formatIsoDate(null)).toBe('Unavailable');
    expect(formatShortIsoDate('2026-04-12')).toBe('12 Apr');
    expect(formatShortIsoDate('')).toBe('—');
    const local = formatLocalTimestamp('2026-04-12T14:30:00Z');
    expect(local).not.toBe('Unavailable');
    expect(local).not.toContain('UTC');
    expect(formatLocalTimestamp('not-a-date', '—')).toBe('—');
  });
});

describe('formatCurrencyAmount shared helpers', () => {
  it('formats numbers and quantities using cached formatters', () => {
    expect(formatQuantity(12.5)).toBe('12.5');
    expect(formatQuantity(-0)).toBe('0');
    expect(formatQuantity(null)).toBe('Unavailable');
    expect(
      formatNumericDisplay(1234.5, { minDecimals: 2, maxDecimals: 2 })
    ).toBe('1,234.50');
  });

  it('standardizes branch labels as CODE — Name', () => {
    expect(
      formatBranchLabel({
        branch_code: 'MED-DT',
        name: 'Downtown Flagship',
        branch_id: '11111111-2222-3333-4444-555555555555',
      })
    ).toBe('MED-DT — Downtown Flagship');
    expect(
      formatBranchLabel({ branch_id: '11111111-2222-3333-4444-555555555555' })
    ).toBe('Branch 11111111');
    expect(formatBranchLabel(null)).toBe('Unavailable');
  });
});
