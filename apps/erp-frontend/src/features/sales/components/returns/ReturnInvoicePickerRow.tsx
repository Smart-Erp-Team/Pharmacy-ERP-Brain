import { formatPaymentStatusLabel } from '../invoices/invoiceFormatters';
import { ReturnWindowHint } from '../invoices/ReturnWindowHint';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatDateTime,
  getInvoicePaymentStatusBadgeVariant,
} from './returnDisplay';

export interface ReturnInvoicePickerRowProps {
  invoice: NormalizedSalesInvoiceSummary;
  fromDate: string;
  disabled: boolean;
  buildInvoiceDetailPath: (id: string) => string;
  onSelectInvoice: (invoiceId: string) => void;
}

export function ReturnInvoicePickerRow({
  invoice,
  fromDate,
  disabled,
  buildInvoiceDetailPath,
  onSelectInvoice,
}: ReturnInvoicePickerRowProps) {
  const isOutsideWindow = Date.parse(invoice.issued_at) < Date.parse(fromDate);
  const isFullyRefunded = invoice.payment_status === 'REFUNDED';
  const selectDisabled = disabled || isOutsideWindow || isFullyRefunded;
  const disabledReason = isFullyRefunded
    ? 'Invoice has already been fully refunded'
    : isOutsideWindow
      ? 'Outside the 14-day return window'
      : undefined;
  return (
    <TableRow>
      <TableCell className="font-semibold">
        {disabled ? (
          invoice.invoice_no
        ) : (
          <Link
            to={buildInvoiceDetailPath(invoice.invoice_id)}
            className="text-primary hover:underline"
          >
            {invoice.invoice_no}
          </Link>
        )}
      </TableCell>
      <TableCell>
        {formatDateTime(invoice.issued_at)}{' '}
        <ReturnWindowHint issuedAt={invoice.issued_at} fromDate={fromDate} />
      </TableCell>
      <TableCell>
        <Badge
          variant={getInvoicePaymentStatusBadgeVariant(invoice.payment_status)}
          dot
        >
          {formatPaymentStatusLabel(invoice.payment_status)}
        </Badge>
      </TableCell>
      <TableCell numeric className="tabular-nums">
        {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
      </TableCell>
      <TableCell numeric className="tabular-nums">
        {formatCurrencyAmount(invoice.refunded_amount, invoice.currency_code)}
      </TableCell>
      <TableCell numeric>
        <div className="flex items-center justify-end gap-1 whitespace-nowrap">
          <Button
            variant="secondary"
            size="xs"
            disabled={selectDisabled}
            title={disabledReason}
            onClick={() => onSelectInvoice(invoice.invoice_id)}
          >
            {isFullyRefunded ? 'Refunded' : 'Select invoice'}
          </Button>
        </div>
      </TableCell>
    </TableRow>
  );
}
