import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceRefundSummary } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatUtcTimestamp,
  getPaymentMethodLabel,
} from './invoiceFormatters';

export interface SalesInvoiceRefundsCardProps {
  refunds: readonly NormalizedSalesInvoiceRefundSummary[];
  currencyCode: string;
  paidAmount: number;
  refundedAmount: number;
  returnsPath: string;
}

export function SalesInvoiceRefundsCard({
  refunds,
  currencyCode,
  paidAmount,
  refundedAmount,
  returnsPath,
}: SalesInvoiceRefundsCardProps) {
  const netAmount = Math.round((paidAmount - refundedAmount) * 100) / 100;

  return (
    <Card>
      <CardHeader
        title="Refunds"
        description={`Total paid: ${formatCurrencyAmount(paidAmount, currencyCode)} · Total refunded: ${formatCurrencyAmount(refundedAmount, currencyCode)} · Net: ${formatCurrencyAmount(netAmount, currencyCode)}`}
      />
      {refunds.length === 0 ? (
        <EmptyState
          title="No refunds recorded"
          description="No cash refunds have been issued against this invoice."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Refunded At</TableHead>
              <TableHead>Sales Return</TableHead>
              <TableHead>Method</TableHead>
              <TableHead>Processed By</TableHead>
              <TableHead numeric>Refund Amount</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {refunds.map((refund) => {
              const processorLabel =
                refund.processed_by_employee_name?.trim() ||
                `Employee ${refund.processed_by_employee_id.slice(0, 8)}`;
              const returnPath = `${returnsPath}/${encodeURIComponent(refund.sales_return_id)}`;

              return (
                <TableRow key={refund.refund_id}>
                  <TableCell
                    printLabel="Refunded At"
                    className="text-text-secondary"
                  >
                    {formatUtcTimestamp(refund.refunded_at)}
                  </TableCell>
                  <TableCell printLabel="Sales Return" className="font-mono">
                    <Link
                      to={returnPath}
                      title={refund.sales_return_id}
                      className="text-primary font-semibold hover:underline"
                    >
                      Return #{refund.sales_return_id.slice(0, 8).toUpperCase()}
                    </Link>
                  </TableCell>
                  <TableCell printLabel="Method">
                    <Badge variant="warning">
                      {getPaymentMethodLabel(refund.method)}
                    </Badge>
                  </TableCell>
                  <TableCell printLabel="Processed By">
                    {processorLabel}
                  </TableCell>
                  <TableCell
                    printLabel="Refund Amount"
                    numeric
                    className="font-mono font-semibold"
                  >
                    {formatCurrencyAmount(refund.amount, currencyCode)}
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
    </Card>
  );
}
