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
import type { SalesOrderLine } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatQuantityDisplay,
} from '../../schemas/salesOrderSchema';

export interface OrderLinesReadOnlyTableProps {
  lines: readonly SalesOrderLine[];
  currencyCode: string;
}

export function OrderLinesReadOnlyTable({
  lines,
  currencyCode,
}: OrderLinesReadOnlyTableProps) {
  return (
    <Card>
      <CardHeader
        title="Order Lines"
        description="Server-computed unit prices, tax snapshots, and line totals."
      />
      {lines.length === 0 ? (
        <EmptyState
          title="No order lines"
          description="This sales order has no line items."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Product</TableHead>
              <TableHead>Unit</TableHead>
              <TableHead numeric>Entered Qty</TableHead>
              <TableHead numeric>Base Qty</TableHead>
              <TableHead numeric>Unit Price</TableHead>
              <TableHead numeric>Tax</TableHead>
              <TableHead numeric>Line Total</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lines.map((line) => {
              const productName = line.product_name ?? 'Product unavailable';
              return (
                <TableRow key={line.order_line_id}>
                  <TableCell>
                    <div className="flex max-w-[240px] flex-col">
                      <span
                        title={productName}
                        className="text-text truncate font-semibold"
                      >
                        {productName}
                      </span>
                      {line.product_sku ? (
                        <span className="text-caption text-text-muted">
                          SKU: {line.product_sku}
                        </span>
                      ) : null}
                    </div>
                  </TableCell>
                  <TableCell>{line.uom_code ?? 'Unit'}</TableCell>
                  <TableCell numeric>
                    {formatQuantityDisplay(line.entered_qty)}
                  </TableCell>
                  <TableCell numeric className="text-text-secondary">
                    {formatQuantityDisplay(line.quantity_base)}
                  </TableCell>
                  <TableCell numeric>
                    {formatCurrencyAmount(
                      line.unit_price_snapshot,
                      currencyCode,
                      'unit'
                    )}
                  </TableCell>
                  <TableCell numeric>
                    {formatCurrencyAmount(
                      line.tax_amount_snapshot,
                      currencyCode
                    )}
                  </TableCell>
                  <TableCell numeric className="font-semibold">
                    {formatCurrencyAmount(line.line_total, currencyCode)}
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
