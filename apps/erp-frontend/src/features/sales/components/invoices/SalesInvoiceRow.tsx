import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import { humanizeEnumCode } from '../../../../lib/formatters/enumLabels';
import { createDetailReturnState } from '../../../../lib/navigationState';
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
  returnToPath?: string;
  showActions?: boolean;
  returnDisabledReason?: string | null;
  onReturn?: () => void;
}

export function SalesInvoiceRow({
  invoice,
  branchLabel,
  detailPath,
  returnToPath,
  showActions = false,
  returnDisabledReason,
  onReturn,
}: SalesInvoiceRowProps) {
  const detailState = returnToPath
    ? createDetailReturnState(returnToPath, 'Back to Completed Sales')
    : undefined;

  const returnDisabled = !onReturn || Boolean(returnDisabledReason);
  const returnHint = returnDisabled
    ? (returnDisabledReason ??
      (invoice.payment_status === 'REFUNDED'
        ? 'Already fully refunded'
        : 'Returns unavailable in this mode'))
    : undefined;

  return (
    <TableRow>
      <TableCell className="font-mono font-semibold">
        <Link
          to={detailPath}
          state={detailState}
          className="text-primary hover:underline"
        >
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
      {showActions ? (
        <TableCell className="text-right">
          <span className="inline-flex" title={returnHint}>
            <Button
              variant="secondary"
              size="xs"
              className="min-w-20"
              disabled={returnDisabled}
              aria-description={returnHint}
              onClick={returnDisabled ? undefined : onReturn}
            >
              Return
            </Button>
          </span>
        </TableCell>
      ) : null}
    </TableRow>
  );
}
