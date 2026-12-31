import { Card, CardHeader } from '../../../../components/ui/Card';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { formatCurrencyAmount, formatUtcTimestamp } from './invoiceFormatters';

export interface SalesInvoiceSummaryCardProps {
  invoice: NormalizedSalesInvoice;
  branchLabel: string;
}

export function SalesInvoiceSummaryCard({
  invoice,
  branchLabel,
}: SalesInvoiceSummaryCardProps) {
  const netAmount =
    Math.round((invoice.paid_amount - invoice.refunded_amount) * 100) / 100;

  return (
    <Card>
      <CardHeader
        title="Invoice summary"
        description={`Issued ${formatUtcTimestamp(invoice.issued_at)} · ${branchLabel}`}
      />
      <dl className="text-body flex flex-col gap-3 p-4 tabular-nums">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Subtotal</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(invoice.subtotal, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Discount</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(
              invoice.discount_total,
              invoice.currency_code
            )}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Tax</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(invoice.tax_total, invoice.currency_code)}
          </dd>
        </div>
        <div className="border-border flex items-baseline justify-between gap-3 border-t pt-3">
          <dt className="text-text font-semibold">Grand Total</dt>
          <dd className="text-metric text-text font-bold tracking-tight">
            {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Total Paid</dt>
          <dd className="text-success font-semibold">
            {formatCurrencyAmount(invoice.paid_amount, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-secondary">Total Refunded</dt>
          <dd className="text-warning font-semibold">
            {formatCurrencyAmount(
              invoice.refunded_amount,
              invoice.currency_code
            )}
          </dd>
        </div>
        <div className="border-border bg-background/50 -mx-4 -mb-4 flex items-baseline justify-between gap-3 rounded-b-lg border-t px-4 py-3">
          <dt className="text-text font-semibold">Net Amount</dt>
          <dd className="text-title text-text font-bold">
            {formatCurrencyAmount(netAmount, invoice.currency_code)}
          </dd>
        </div>
      </dl>
    </Card>
  );
}
