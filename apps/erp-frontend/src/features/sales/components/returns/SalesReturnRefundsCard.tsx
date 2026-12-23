import { CopyButton } from '../../../../components/ui/CopyButton';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type {
  NormalizedSalesReturnRefundSummary,
  SalesRefundStatus,
} from '../../../../types/api';
import { formatFallbackEntityLabel } from '../../../../lib/formatters/copyHelpers';
import {
  getPaymentMethodLabel,
  humanizeEnumCode,
} from '../../../../lib/formatters/enumLabels';
import { SETTLE_REFUND_CLOUD_TOOLTIP } from '../../schemas/settleRefundSchema';
import {
  formatCurrencyAmount,
  formatDateTime,
  getRefundStatusBadgeVariant,
} from './returnDisplay';

export interface SalesReturnRefundsCardProps {
  refundStatus: SalesRefundStatus;
  refunds: readonly NormalizedSalesReturnRefundSummary[];
  currencyCode?: string;
  showSettleRefund?: boolean;
  isBranchLocal?: boolean;
  onSettleRefund?: () => void;
}

export function SalesReturnRefundsCard({
  refundStatus,
  refunds,
  currencyCode,
  showSettleRefund = false,
  isBranchLocal = false,
  onSettleRefund,
}: SalesReturnRefundsCardProps) {
  const showNoRefundNotice =
    refunds.length === 0 || refundStatus === 'NOT_REFUNDED';

  return (
    <Card>
      <CardHeader
        title="Refunds"
        description="Cash refunds recorded for this sales return."
        action={
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={getRefundStatusBadgeVariant(refundStatus)}>
              {humanizeEnumCode(refundStatus)}
            </Badge>
            {showSettleRefund ? (
              <span
                className="inline-flex"
                title={isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP}
              >
                <Button
                  variant="primary"
                  disabled={!isBranchLocal}
                  aria-description={
                    isBranchLocal ? undefined : SETTLE_REFUND_CLOUD_TOOLTIP
                  }
                  onClick={onSettleRefund}
                >
                  Settle Cash Refund
                </Button>
              </span>
            ) : null}
          </div>
        }
      />
      {showNoRefundNotice ? (
        <div className="p-4">
          <Alert variant="info" title="No cash refund issued">
            This sales return was recorded with refund status{' '}
            {humanizeEnumCode(refundStatus)} and has no cash refunds.
          </Alert>
        </div>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Refund ID</TableHead>
              <TableHead>Method</TableHead>
              <TableHead>Processed By</TableHead>
              <TableHead>Refunded At</TableHead>
              <TableHead numeric>Amount</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {refunds.map((refund) => (
              <TableRow key={refund.refund_id}>
                <TableCell printLabel="Refund ID">
                  <div className="flex items-center gap-1">
                    <span className="font-mono" title={refund.refund_id}>
                      #{refund.refund_id.slice(0, 8).toUpperCase()}
                    </span>
                    <CopyButton value={refund.refund_id} label="refund ID" />
                  </div>
                </TableCell>
                <TableCell printLabel="Method">
                  <Badge variant="neutral">
                    {getPaymentMethodLabel(refund.method)}
                  </Badge>
                </TableCell>
                <TableCell printLabel="Processed By">
                  {(() => {
                    const name = refund.processed_by_employee_name?.trim();
                    if (name) return name;
                    const fallback = formatFallbackEntityLabel(
                      'employee',
                      refund.processed_by_employee_id
                    );
                    return <span title={fallback.title}>{fallback.label}</span>;
                  })()}
                </TableCell>
                <TableCell printLabel="Refunded At">
                  {formatDateTime(refund.refunded_at)}
                </TableCell>
                <TableCell
                  printLabel="Amount"
                  numeric
                  className="font-semibold tabular-nums"
                >
                  {formatCurrencyAmount(refund.amount, currencyCode ?? 'EGP')}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </Card>
  );
}
