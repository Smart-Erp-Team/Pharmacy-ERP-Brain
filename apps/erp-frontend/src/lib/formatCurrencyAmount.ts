const money = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const unitPrice = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});

// Keep unit prices precise. Document amounts are displayed to the cent.
export function formatCurrencyAmount(
  value: number | null | undefined,
  currencyCode?: string | null,
  precision: 'amount' | 'unit' = 'amount'
): string {
  if (typeof value !== 'number' || !Number.isFinite(value))
    return 'Unavailable';
  const code = currencyCode?.trim();
  const formatted = (precision === 'unit' ? unitPrice : money).format(
    Math.abs(value)
  );
  const sign = value < 0 && formatted !== '0.00' ? '-' : '';
  return sign + (code ? code + ' ' : '') + formatted;
}

// Comparing fractional cents against a fixed epsilon rejects valid amounts
// at larger magnitudes. Require an exact round-trip through safe integer cents.
export function hasAtMostTwoDecimals(value: number): boolean {
  const cents = Math.round(value * 100);
  return Number.isSafeInteger(cents) && cents / 100 === value;
}
