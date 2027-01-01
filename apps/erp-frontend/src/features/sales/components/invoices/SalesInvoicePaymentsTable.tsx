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
import type { NormalizedSalesInvoicePaymentSummary } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatUtcTimestamp,
  getPaymentMethodLabel,
} from './invoiceFormatters';

export interface SalesInvoicePaymentsTableProps {
  payments: readonly NormalizedSalesInvoicePaymentSummary[];
  currencyCode: string;
}

export function SalesInvoicePaymentsTable({
  payments,
  currencyCode,
}: SalesInvoicePaymentsTableProps) {
  return (
    <Card>
      <CardHeader
        title="Payments"
        description="Cash payments recorded when this invoice was settled."
      />
      {payments.length === 0 ? (
        <EmptyState
          title="No payments recorded"
          description="No payment records are attached to this invoice."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Paid At</TableHead>
              <TableHead>Method</TableHead>
              <TableHead>Received By</TableHead>
              <TableHead>Note</TableHead>
              <TableHead numeric>Amount Due</TableHead>
              <TableHead numeric>Tendered</TableHead>
              <TableHead numeric>Change</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {payments.map((payment) => {
              const receiverLabel =
                payment.received_by_employee_name?.trim() ||
                `Employee ${payment.received_by_employee_id.slice(0, 8)}`;

              return (
                <TableRow key={payment.payment_id}>
                  <TableCell
                    printLabel="Paid At"
                    className="text-text-secondary"
                  >
                    {formatUtcTimestamp(payment.paid_at)}
                  </TableCell>
                  <TableCell printLabel="Method">
                    <Badge variant="info">
                      {getPaymentMethodLabel(payment.method)}
                    </Badge>
                  </TableCell>
                  <TableCell printLabel="Received By">
                    {receiverLabel}
                  </TableCell>
                  <TableCell printLabel="Note" className="text-text-secondary">
                    {payment.note?.trim() ? (
                      <span
                        title={payment.note.trim()}
                        className="block max-w-[220px] truncate"
                      >
                        {payment.note.trim()}
                      </span>
                    ) : (
                      '—'
                    )}
                  </TableCell>
                  <TableCell
                    printLabel="Amount Due"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatCurrencyAmount(payment.amount_due, currencyCode)}
                  </TableCell>
                  <TableCell
                    printLabel="Tendered"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatCurrencyAmount(
                      payment.cash_tendered_amount,
                      currencyCode
                    )}
                  </TableCell>
                  <TableCell
                    printLabel="Change"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatCurrencyAmount(payment.change_amount, currencyCode)}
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
