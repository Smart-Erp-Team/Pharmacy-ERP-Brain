import { formatUtcTimestamp } from '../invoices/invoiceFormatters';
import { Link, useLocation } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { TableCell, TableRow } from '../../../../components/ui/Table';
import type { NormalizedSalesReturnSummary } from '../../../../types/api';
import { humanizeEnumCode } from '../../../../lib/formatters/enumLabels';
import { createDetailReturnState } from '../../../../lib/navigationState';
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
  showActions?: boolean;
  canSettleRefund?: boolean;
  isBranchLocal?: boolean;
  enrolledBranchId?: string | null;
  onSettleRefund?: (item: NormalizedSalesReturnSummary) => void;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

const SETTLE_REFUND_FOREIGN_BRANCH_TOOLTIP =
  'Cash refunds can only be settled on the terminal enrolled for this branch';

export function SalesReturnTableRow({
  item,
  branchLabel,
  showActions = false,
  canSettleRefund = false,
  isBranchLocal = false,
  enrolledBranchId,
  onSettleRefund,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
}: SalesReturnTableRowProps) {
  const location = useLocation();
  const currentListPath = `${location.pathname}${location.search}`;
  const detailHref = buildReturnDetailPath(item.return_id);
  const invoiceHref = buildInvoiceDetailPath(item.invoice_id);
  const showSettleAction =
    canSettleRefund &&
    item.status === 'POSTED' &&
    item.refund_status === 'NOT_REFUNDED';
  const isForeignBranch =
    isBranchLocal &&
    enrolledBranchId !== undefined &&
    (!enrolledBranchId || item.branch_id !== enrolledBranchId);
  const settleDisabled = !isBranchLocal || isForeignBranch;
  const settleTooltip = !isBranchLocal
    ? SETTLE_REFUND_CLOUD_TOOLTIP
    : isForeignBranch
      ? SETTLE_REFUND_FOREIGN_BRANCH_TOOLTIP
      : undefined;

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
          state={createDetailReturnState(
            currentListPath,
            'Back to Returns & Refunds'
          )}
          className="text-primary hover:underline"
        >
          {formatReturnInvoiceLabel(item)}
        </Link>
      </TableCell>
      <TableCell>{formatUtcTimestamp(item.received_at)}</TableCell>
      <TableCell>{formatReturnBranch(branchLabel, item.branch_id)}</TableCell>
      <TableCell>
        <span
          title={humanizeEnumCode(item.reason_code)}
          className="block max-w-[200px] truncate"
        >
          {humanizeEnumCode(item.reason_code)}
        </span>
      </TableCell>
      <TableCell>
        <Badge variant={getReturnStatusBadgeVariant(item.status)} dot>
          {humanizeEnumCode(item.status)}
        </Badge>
      </TableCell>
      <TableCell>
        <Badge variant={getRefundStatusBadgeVariant(item.refund_status)}>
          {humanizeEnumCode(item.refund_status)}
        </Badge>
      </TableCell>
      <TableCell numeric className="font-semibold tabular-nums">
        {formatCurrencyAmount(item.refund_amount, 'EGP')}
      </TableCell>
      {showActions ? (
        <TableCell className="text-right whitespace-nowrap">
          {showSettleAction ? (
            <span className="inline-flex" title={settleTooltip}>
              <Button
                variant="secondary"
                size="xs"
                disabled={settleDisabled}
                aria-description={settleTooltip}
                onClick={() => onSettleRefund?.(item)}
              >
                Settle Cash Refund
              </Button>
            </span>
          ) : (
            <span className="text-text-muted">—</span>
          )}
        </TableCell>
      ) : null}
    </TableRow>
  );
}
