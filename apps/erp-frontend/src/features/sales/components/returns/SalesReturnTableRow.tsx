import { formatUtcTimestamp } from '../invoices/invoiceFormatters';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesReturnSummary } from '../../../../types/api';
import {
  formatCurrencyAmount,
  getRefundStatusBadgeVariant,
  getReturnStatusBadgeVariant,
} from './returnDisplay';

export interface SalesReturnTableRowProps {
  item: NormalizedSalesReturnSummary;
  branchLabel?: string;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnTableRow({
  item,
  branchLabel,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
}: SalesReturnTableRowProps) {
  const detailHref = buildReturnDetailPath(item.return_id);
  const invoiceHref = buildInvoiceDetailPath(item.invoice_id);

  return (
    <TableRow>
      <TableCell className="font-semibold">
        <Link to={detailHref} className="text-primary hover:underline">
          {item.return_no}
        </Link>
      </TableCell>
      <TableCell>
        <Link to={invoiceHref} className="text-primary hover:underline">
          {item.invoice_no ?? item.invoice_id}
        </Link>
      </TableCell>
      <TableCell>{formatUtcTimestamp(item.received_at)}</TableCell>
      <TableCell>{branchLabel ?? item.branch_id}</TableCell>
      <TableCell>{item.reason_code}</TableCell>
      <TableCell>
        <Badge variant={getReturnStatusBadgeVariant(item.status)} dot>
          {item.status}
        </Badge>
      </TableCell>
      <TableCell>
        <Badge variant={getRefundStatusBadgeVariant(item.refund_status)}>
          {item.refund_status}
        </Badge>
      </TableCell>
      <TableCell numeric className="font-semibold tabular-nums">
        {formatCurrencyAmount(item.refund_amount)}
      </TableCell>
      <TableCell numeric>
        <Link
          to={detailHref}
          className="text-primary text-body-sm font-semibold hover:underline"
        >
          View details
        </Link>
      </TableCell>
    </TableRow>
  );
}
