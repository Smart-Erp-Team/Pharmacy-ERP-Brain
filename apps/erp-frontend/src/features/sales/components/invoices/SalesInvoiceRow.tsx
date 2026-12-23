import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { Eye } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { humanizeEnumCode } from '../../../../lib/formatters/enumLabels';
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
  onReturn?: () => void;
}

export function SalesInvoiceRow({
  invoice,
  branchLabel,
  detailPath,
  onReturn,
}: SalesInvoiceRowProps) {
  return (
    <TableRow>
      <TableCell className="font-mono font-semibold">
        <Link to={detailPath} className="text-primary hover:underline">
          {invoice.invoice_no}
        </Link>
      </TableCell>
      <TableCell className="text-text-secondary">
        {formatUtcTimestamp(invoice.issued_at)}
      </TableCell>
      <TableCell>{branchLabel}</TableCell>
      <TableCell>
        <div className="flex flex-wrap items-center gap-1.5">
          {invoice.status !== 'ISSUED' ? (
            <Badge variant={getInvoiceStatusBadgeVariant(invoice.status)}>
              {humanizeEnumCode(invoice.status)}
            </Badge>
          ) : null}
          <Badge
            variant={getPaymentStatusBadgeVariant(invoice.payment_status)}
            dot
          >
            {formatPaymentStatusLabel(invoice.payment_status)}
          </Badge>
        </div>
      </TableCell>
      <TableCell numeric className="font-sans font-semibold tabular-nums">
        {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
      </TableCell>
      <TableCell numeric className="font-sans tabular-nums">
        {formatCurrencyAmount(invoice.paid_amount, invoice.currency_code)}
      </TableCell>
      <TableCell numeric className="font-sans tabular-nums">
        {formatCurrencyAmount(invoice.refunded_amount, invoice.currency_code)}
      </TableCell>
      <TableCell>
        <div className="flex items-center justify-end gap-1 whitespace-nowrap">
          <Link
            to={detailPath}
            aria-label={`View invoice ${invoice.invoice_no}`}
            className={buttonVariants({ variant: 'ghost', size: 'xs' })}
          >
            <Eye className="h-3.5 w-3.5" aria-hidden="true" />
            View details
          </Link>
          {onReturn ? (
            <button
              type="button"
              onClick={onReturn}
              aria-label={`Return invoice ${invoice.invoice_no}`}
              className={buttonVariants({ variant: 'secondary', size: 'xs' })}
            >
              Return
            </button>
          ) : null}
        </div>
      </TableCell>
    </TableRow>
  );
}
