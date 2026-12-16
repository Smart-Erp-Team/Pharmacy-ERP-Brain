import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { formatUtcTimestamp } from '../invoices/invoiceFormatters';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesReturnSummary } from '../../../../types/api';
import { SETTLE_REFUND_CLOUD_TOOLTIP } from '../../schemas/settleRefundSchema';
import {
  formatReturnInvoiceLabel,
  formatReturnBranch,
  formatCurrencyAmount,
  getRefundStatusBadgeVariant,
  getReturnStatusBadgeVariant,
} from './returnDisplay';

export interface SalesReturnTableRowProps {
  item: NormalizedSalesReturnSummary;
  branchLabel?: string;
  canSettleRefund?: boolean;
  isBranchLocal?: boolean;
  onSettleRefund?: (item: NormalizedSalesReturnSummary) => void;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesReturnTableRow({
  item,
  branchLabel,
  canSettleRefund = false,
  isBranchLocal = false,
  onSettleRefund,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
}: SalesReturnTableRowProps) {
  const detailHref = buildReturnDetailPath(item.return_id);
  const invoiceHref = buildInvoiceDetailPath(item.invoice_id);
  const showSettleAction =
    canSettleRefund &&
    item.status === 'POSTED' &&
    item.refund_status === 'NOT_REFUNDED';

  return (
    <TableRow>
      <TableCell className="font-semibold">
        <Link to={detailHref} className="text-primary hover:underline">
          {item.return_no}
        </Link>
      </TableCell>
      <TableCell>
        <Link
          to={invoiceHref}
          title={item.invoice_id}
          className="text-primary hover:underline"
        >
          {formatReturnInvoiceLabel(item)}
        </Link>
      </TableCell>
      <TableCell>{formatUtcTimestamp(item.received_at)}</TableCell>
      <TableCell>{formatReturnBranch(branchLabel, item.branch_id)}</TableCell>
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
        <div className="flex items-center justify-end gap-1 whitespace-nowrap">
          {showSettleAction ? (
            <span
              className="inline-flex"
              title={isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP}
            >
              <Button
                variant="secondary"
                size="xs"
                disabled={!isBranchLocal}
                aria-description={
                  isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP
                }

                onClick={() => onSettleRefund?.(item)}
              >
                Settle Cash Refund
              </Button>
            </span>
          ) : null}
          <Link
            to={detailHref}
            className={buttonVariants({ variant: 'ghost', size: 'xs' })}
          >
            View details
          </Link>
        </div>
      </TableCell>
    </TableRow>
  );
}
