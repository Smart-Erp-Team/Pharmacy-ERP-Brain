import { Link } from 'react-router-dom';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { formatCurrencyAmount, formatUtcTimestamp } from './invoiceFormatters';

export interface SalesInvoiceSummaryCardProps {
  invoice: NormalizedSalesInvoice;
  branchLabel: string;
  orderDetailPath: string;
}

export function SalesInvoiceSummaryCard({
  invoice,
  branchLabel,
  orderDetailPath,
}: SalesInvoiceSummaryCardProps) {
  const netAmount =
    Math.round((invoice.paid_amount - invoice.refunded_amount) * 100) / 100;

  return (
    <Card>
      <CardHeader
        title="Invoice summary"
        description={`Issued ${formatUtcTimestamp(invoice.issued_at)} · ${branchLabel}`}
        action={
          <Link
            to={orderDetailPath}
            className="no-print text-body text-primary font-semibold hover:underline"
          >
            Source order
          </Link>
        }
      />
      <dl className="grid grid-cols-2 gap-4 p-4 sm:grid-cols-3 lg:grid-cols-7">
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Subtotal
          </dt>
          <dd className="text-body text-text font-mono font-semibold">
            {formatCurrencyAmount(invoice.subtotal, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Discount
          </dt>
          <dd className="text-body text-text font-mono font-semibold">
            {formatCurrencyAmount(
              invoice.discount_total,
              invoice.currency_code
            )}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Tax
          </dt>
          <dd className="text-body text-text font-mono font-semibold">
            {formatCurrencyAmount(invoice.tax_total, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Grand Total
          </dt>
          <dd className="text-body text-text font-mono font-bold">
            {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Total Paid
          </dt>
          <dd className="text-body text-success font-mono font-semibold">
            {formatCurrencyAmount(invoice.paid_amount, invoice.currency_code)}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Total Refunded
          </dt>
          <dd className="text-body text-warning font-mono font-semibold">
            {formatCurrencyAmount(
              invoice.refunded_amount,
              invoice.currency_code
            )}
          </dd>
        </div>
        <div className="flex flex-col gap-1">
          <dt className="text-caption text-text-muted font-semibold uppercase">
            Net Amount
          </dt>
          <dd className="text-body text-text font-mono font-bold">
            {formatCurrencyAmount(netAmount, invoice.currency_code)}
          </dd>
        </div>
      </dl>
    </Card>
  );
}
