import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { Link } from 'react-router-dom';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { SalesOrderSummary } from '../../../../types/api';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';
import { formatUtcTimestamp } from '../invoices/invoiceFormatters';
import { OrderStatusBadge } from './OrderStatusBadge';

export interface OrdersTableRowProps {
  order: SalesOrderSummary;
  branchLabel: string;
  detailPath: string;
}

export function OrdersTableRow({
  order,
  branchLabel,
  detailPath,
}: OrdersTableRowProps) {
  const actionLabel = order.order_status === 'DRAFT' ? 'Open draft' : 'View';

  return (
    <TableRow>
      <TableCell className="font-semibold">
        <Link
          to={detailPath}
          className="text-primary hover:text-primary-hover hover:underline"
        >
          {order.order_no}
        </Link>
      </TableCell>
      <TableCell>
        <OrderStatusBadge status={order.order_status} />
      </TableCell>
      <TableCell className="text-text-secondary">{branchLabel}</TableCell>
      <TableCell numeric className="tabular-nums">
        {order.line_count}
      </TableCell>
      <TableCell className="text-text-secondary tabular-nums">
        {formatUtcTimestamp(order.created_at)}
      </TableCell>
      <TableCell numeric className="font-sans font-semibold tabular-nums">
        {formatCurrencyAmount(order.estimated_grand_total, order.currency_code)}
      </TableCell>
      <TableCell numeric>
        <div className="flex items-center justify-end gap-1 whitespace-nowrap">
          <Link
            to={detailPath}
            className={buttonVariants({ variant: 'ghost', size: 'xs' })}
          >
            {actionLabel}
          </Link>
        </div>
      </TableCell>
    </TableRow>
  );
}
