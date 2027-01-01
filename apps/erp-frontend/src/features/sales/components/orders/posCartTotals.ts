import {
  parsePositiveNumber,
  type SalesOrderLineFormValues,
} from '../../schemas/salesOrderSchema';

function roundMoney2(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

export function computeCartTotalsPreview(
  lines: readonly SalesOrderLineFormValues[]
): {
  subtotal: number | null;
  tax: number | null;
  total: number | null;
} {
  if (lines.length === 0) {
    return { subtotal: 0, tax: 0, total: 0 };
  }
  let subtotal = 0;
  let tax = 0;
  let hasAllTaxRates = true;

  for (const line of lines) {
    const unitPrice = line.unit_price_preview ?? null;
    if (unitPrice === null) {
      return { subtotal: null, tax: null, total: null };
    }
    const qty = parsePositiveNumber(line.entered_qty);
    if (qty === null) continue;
    const lineSubtotal = roundMoney2(qty * unitPrice);
    subtotal += lineSubtotal;
    if (
      typeof line.tax_rate_preview === 'number' &&
      Number.isFinite(line.tax_rate_preview)
    ) {
      tax += roundMoney2(lineSubtotal * line.tax_rate_preview);
    } else {
      hasAllTaxRates = false;
    }
  }

  const roundedSubtotal = roundMoney2(subtotal);
  if (!hasAllTaxRates) {
    return { subtotal: roundedSubtotal, tax: null, total: null };
  }
  const roundedTax = roundMoney2(tax);
  return {
    subtotal: roundedSubtotal,
    tax: roundedTax,
    total: roundMoney2(roundedSubtotal + roundedTax),
  };
}
