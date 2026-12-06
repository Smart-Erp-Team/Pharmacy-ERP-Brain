import { Eye } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatPaymentStatusLabel,
  formatUtcTimestamp,
  getInvoiceStatusBadgeVariant,
  getPaymentStatusBadgeVariant,
} from './invoiceFormatters';

export interface SalesInvoiceRowProps {
  invoice: NormalizedSalesInvoiceSummary;
  branchLabel: string;
  detailPath: string;
}

export function SalesInvoiceRow({
  invoice,
  branchLabel,
  detailPath,
}: SalesInvoiceRowProps) {
  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold">
        {invoice.invoice_no}
      </TableCell>
      <TableCell className="text-text-secondary">
        {formatUtcTimestamp(invoice.issued_at)}
      </TableCell>
      <TableCell>{branchLabel}</TableCell>
      <TableCell>
        <div className="flex flex-wrap items-center gap-1.5">
          <Badge variant={getInvoiceStatusBadgeVariant(invoice.status)}>
            {invoice.status}
          </Badge>
          <Badge
            variant={getPaymentStatusBadgeVariant(invoice.payment_status)}
            dot
          >
            {formatPaymentStatusLabel(invoice.payment_status)}
          </Badge>
        </div>
      </TableCell>
      <TableCell numeric className="font-mono font-semibold">
        {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
      </TableCell>
      <TableCell numeric className="font-mono">
        {formatCurrencyAmount(invoice.paid_amount, invoice.currency_code)}
      </TableCell>
      <TableCell numeric className="font-mono">
        {formatCurrencyAmount(invoice.refunded_amount, invoice.currency_code)}
      </TableCell>
      <TableCell>
        <Link
          to={detailPath}
          aria-label={`View invoice ${invoice.invoice_no}`}
          className="border-border-strong bg-surface text-body text-text hover:bg-background focus-visible:ring-primary/40 inline-flex min-h-8 items-center gap-1.5 rounded-sm border px-2.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
        >
          <Eye className="h-3.5 w-3.5" aria-hidden="true" />
          View
        </Link>
      </TableCell>
    </TableRow>
  );
}
