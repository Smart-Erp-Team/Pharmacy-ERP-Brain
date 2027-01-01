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
import { getReturnDispositionLabel } from '../../../../lib/formatters/enumLabels';
import type { NormalizedSalesReturnLineDetail } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatQuantityValue,
  getDispositionBadgeVariant,
} from './returnDisplay';

export interface SalesReturnLinesTableProps {
  lines: readonly NormalizedSalesReturnLineDetail[];
  currencyCode?: string;
}

export function SalesReturnLinesTable({
  lines,
  currencyCode,
}: SalesReturnLinesTableProps) {
  return (
    <Card>
      <CardHeader
        title="Returned lines"
        description="Quantities are recorded in base units with server-selected batch and destination locations."
      />
      {lines.length === 0 ? (
        <EmptyState
          title="No return lines recorded"
          description="No returned line items were returned by the server for this record."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Product</TableHead>
              <TableHead>Batch</TableHead>
              <TableHead>Destination Location</TableHead>
              <TableHead>Disposition</TableHead>
              <TableHead numeric>Quantity (base units)</TableHead>
              <TableHead numeric>Refund Amount</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lines.map((line) => {
              const productName = line.product_name ?? 'Unavailable';
              return (
                <TableRow key={line.return_line_id}>
                  <TableCell printLabel="Product">
                    <div className="flex max-w-[240px] flex-col gap-0.5">
                      <span
                        title={productName}
                        className="text-text truncate font-semibold"
                      >
                        {productName}
                      </span>
                      <span className="text-text-muted">
                        {line.product_sku ?? 'SKU unavailable'}
                      </span>
                    </div>
                  </TableCell>
                  <TableCell printLabel="Batch">
                    {line.batch_number ?? 'Batch unavailable'}
                  </TableCell>
                  <TableCell printLabel="Destination Location">
                    {line.destination_location_code ?? 'Location unavailable'}
                  </TableCell>
                  <TableCell printLabel="Disposition">
                    <Badge
                      variant={getDispositionBadgeVariant(line.disposition)}
                      dot
                    >
                      {getReturnDispositionLabel(line.disposition)}
                    </Badge>
                  </TableCell>
                  <TableCell
                    printLabel="Quantity (base units)"
                    numeric
                    className="font-semibold tabular-nums"
                  >
                    {formatQuantityValue(line.quantity_base)} base units
                  </TableCell>
                  <TableCell
                    printLabel="Refund Amount"
                    numeric
                    className="font-semibold tabular-nums"
                  >
                    {formatCurrencyAmount(
                      line.refund_amount,
                      currencyCode ?? 'EGP'
                    )}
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
