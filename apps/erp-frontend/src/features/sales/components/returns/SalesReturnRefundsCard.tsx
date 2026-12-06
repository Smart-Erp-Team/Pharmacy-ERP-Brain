import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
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
import {
  formatCurrencyAmount,
  formatDateTime,
  getRefundStatusBadgeVariant,
} from './returnDisplay';

export interface SalesReturnRefundsCardProps {
  refundStatus: SalesRefundStatus;
  refunds: readonly NormalizedSalesReturnRefundSummary[];
}

export function SalesReturnRefundsCard({
  refundStatus,
  refunds,
}: SalesReturnRefundsCardProps) {
  const showNoRefundNotice =
    refunds.length === 0 || refundStatus === 'NOT_REFUNDED';

  return (
    <Card>
      <CardHeader
        title="Refunds"
        description="Cash refund disbursements recorded for this sales return."
        action={
          <Badge variant={getRefundStatusBadgeVariant(refundStatus)}>
            {refundStatus}
          </Badge>
        }
      />
      {showNoRefundNotice ? (
        <div className="p-4">
          <Alert variant="info" title="No cash refund issued">
            This sales return was posted with refund status {refundStatus} and
            has no cash refund disbursements.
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
                <TableCell className="font-mono">{refund.refund_id}</TableCell>
                <TableCell>
                  <Badge variant="neutral">{refund.method}</Badge>
                </TableCell>
                <TableCell>
                  {refund.processed_by_employee_name ??
                    refund.processed_by_employee_id}
                </TableCell>
                <TableCell>{formatDateTime(refund.refunded_at)}</TableCell>
                <TableCell numeric className="font-semibold tabular-nums">
                  {formatCurrencyAmount(refund.amount)}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </Card>
  );
}
