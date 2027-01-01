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
import type { NormalizedSalesInvoiceLine } from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatNumericQty,
  formatTaxRatePercent,
} from './invoiceFormatters';

export interface SalesInvoiceLinesTableProps {
  lines: readonly NormalizedSalesInvoiceLine[];
  currencyCode: string;
}

export function SalesInvoiceLinesTable({
  lines,
  currencyCode,
}: SalesInvoiceLinesTableProps) {
  return (
    <Card>
      <CardHeader
        title="Invoice line items"
        description="Historical price, tax, UOM, and product snapshots captured at sale completion."
      />
      {lines.length === 0 ? (
        <EmptyState
          title="No invoice lines"
          description="No line items were recorded on this invoice."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Product</TableHead>
              <TableHead numeric>Sold Qty &amp; UOM</TableHead>
              <TableHead numeric>Base Qty</TableHead>
              <TableHead numeric>Unit Price</TableHead>
              <TableHead numeric>Discount</TableHead>
              <TableHead numeric>Tax</TableHead>
              <TableHead numeric>Line Total</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lines.map((line) => {
              const uomLabel = line.uom_code?.trim() || 'Unit';
              const productName =
                line.product_name?.trim() || 'Product unavailable';
              const productSku = line.product_sku?.trim() || 'SKU unavailable';

              return (
                <TableRow key={line.invoice_line_id}>
                  <TableCell printLabel="Product">
                    <div className="flex max-w-[240px] flex-col">
                      <span
                        title={productName}
                        className="text-text truncate font-semibold"
                      >
                        {productName}
                      </span>
                      <span className="text-body-sm text-text-muted font-mono">
                        {productSku}
                      </span>
                    </div>
                  </TableCell>
                  <TableCell
                    printLabel="Sold Qty &amp; UOM"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    <div className="flex flex-col items-end">
                      <span className="text-text font-medium">
                        {formatNumericQty(line.entered_qty)} {uomLabel}
                      </span>
                      <span className="text-body-sm text-text-muted">
                        1 {uomLabel} ={' '}
                        {formatNumericQty(line.conversion_snapshot)} base units
                      </span>
                    </div>
                  </TableCell>
                  <TableCell
                    printLabel="Base Qty"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatNumericQty(line.quantity_base)}
                  </TableCell>
                  <TableCell
                    printLabel="Unit Price"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatCurrencyAmount(
                      line.unit_price_snapshot,
                      currencyCode,
                      'unit'
                    )}
                  </TableCell>
                  <TableCell
                    printLabel="Discount"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    {formatCurrencyAmount(line.discount_amount, currencyCode)}
                  </TableCell>
                  <TableCell
                    printLabel="Tax"
                    numeric
                    className="font-sans tabular-nums"
                  >
                    <div className="flex flex-col items-end">
                      <span>
                        {formatCurrencyAmount(line.tax_amount, currencyCode)}
                      </span>
                      <span className="text-body-sm text-text-muted">
                        ({formatTaxRatePercent(line.tax_rate_snapshot)})
                      </span>
                    </div>
                  </TableCell>
                  <TableCell
                    printLabel="Line Total"
                    numeric
                    className="font-sans font-semibold tabular-nums"
                  >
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
