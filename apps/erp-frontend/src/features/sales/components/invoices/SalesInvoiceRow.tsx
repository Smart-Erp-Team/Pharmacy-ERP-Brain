import { Eye, Printer, RotateCcw } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import { humanizeEnumCode } from '../../../../lib/formatters/enumLabels';
import { createDetailReturnState } from '../../../../lib/navigationState';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import {
  SalesRowActionsPopover,
  type SalesRowActionItem,
} from '../SalesRowActionsPopover';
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
  returnDisabledReason?: string | null;
  onPrintReceipt?: () => void;
  onReturn?: () => void;
}

export function SalesInvoiceRow({
  invoice,
  branchLabel,
  detailPath,
  returnToPath,
  returnDisabledReason,
  onPrintReceipt,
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

  const menuItems: SalesRowActionItem[] = [
    {
      key: 'details',
      label: 'View Full Details',
      icon: <Eye className="h-3.5 w-3.5" aria-hidden="true" />,
      to: detailPath,
      state: detailState,
    },
    ...(onPrintReceipt
      ? [
          {
            key: 'print',
            label: 'Print Receipt',
            icon: <Printer className="h-3.5 w-3.5" aria-hidden="true" />,
            onClick: onPrintReceipt,
          },
        ]
      : []),
    {
      key: 'return',
      label: 'Create Return',
      icon: <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />,
      disabled: returnDisabled,
      hint: returnHint,
      onClick: onReturn,
    },
  ];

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
      <TableCell className="text-right">
        <SalesRowActionsPopover
          triggerAriaLabel={`Actions for invoice ${invoice.invoice_no}`}
          items={menuItems}
        />
      </TableCell>
    </TableRow>
  );
}
