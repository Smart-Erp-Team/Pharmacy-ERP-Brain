import { useEffect, useRef } from 'react';
import { CopyButton } from '../../../../components/ui/CopyButton';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { SalesPrintButton } from '../SalesPrintButton';
import type {
  SalesOrder,
  NormalizedCompleteSalesOrderResult,
} from '../../../../types/api';
import {
  formatCurrencyAmount,
  formatQuantityDisplay,
} from '../../schemas/salesOrderSchema';

export interface CheckoutReceiptViewProps {
  order: SalesOrder;
  result: NormalizedCompleteSalesOrderResult;
}

export function CheckoutReceiptView({
  result,
  order,
}: CheckoutReceiptViewProps) {
  const { currency_code: currency, payment } = result;

  const title = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    title.current?.focus();
  }, []);
  const byId = new Map(order.lines.map((line) => [line.order_line_id, line]));
  return (
    <div
      data-testid="checkout-receipt-view"
      className="sales-document flex flex-col gap-4 tabular-nums"
    >
      <div className="flex items-center justify-between gap-2">
        <h2 ref={title} tabIndex={-1} className="text-title">
          Sales Receipt
        </h2>
        <SalesPrintButton documentName="Receipt" />
      </div>
      <Alert
        variant="success"
        title="Sale completed — authoritative server receipt"
      >
        Order <strong className="text-text">{result.order_no}</strong> has been
        settled in full and posted to branch inventory.
      </Alert>

      <ol className="hidden print:block">
        {result.lines.map((line) => {
          const source = byId.get(line.source_order_line_id);
          const product =
            source?.product_id === line.product_id ? source : undefined;
          const unit =
            product?.product_uom_id === line.product_uom_id
              ? product.uom_code?.trim() || line.product_uom_id
              : line.product_uom_id;
          return (
            <li
              className="border-border border-b py-2"
              key={line.invoice_line_id}
            >
              <strong>
                {product?.product_name?.trim() ||
                  product?.product_sku?.trim() ||
                  line.product_id}
              </strong>
              <div className="flex justify-between gap-2">
                <span>
                  {formatQuantityDisplay(line.entered_qty)} {unit} ×{' '}
                  {formatCurrencyAmount(
                    line.unit_price_snapshot,
                    currency,
                    'unit'
                  )}
                </span>
                <strong>
                  {formatCurrencyAmount(line.line_total, currency)}
                </strong>
              </div>
              {line.discount_amount !== 0 && (
                <div>
                  Discount{' '}
                  {formatCurrencyAmount(line.discount_amount, currency)}
                </div>
              )}
              {line.tax_amount !== 0 && (
                <div>Tax {formatCurrencyAmount(line.tax_amount, currency)}</div>
              )}
            </li>
          );
        })}
      </ol>
      <dl className="border-border bg-background/50 divide-border text-body divide-y rounded-md border">
        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Invoice Number</dt>
          <dd className="text-text flex items-center gap-2 font-semibold">
            <span>{result.invoice_no}</span>
            <Badge variant="success">{result.payment_status}</Badge>
          </dd>
        </div>

        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Grand Total</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(result.grand_total, currency)}
          </dd>
        </div>

        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Amount Paid (Cash Tendered)</dt>
          <dd className="text-text font-semibold">
            {formatCurrencyAmount(payment.cash_tendered_amount, currency)}
          </dd>
        </div>

        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Change Amount</dt>
          <dd className="text-title text-success">
            {formatCurrencyAmount(payment.change_amount, currency)}
          </dd>
        </div>

        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Payment Method</dt>
          <dd className="text-text font-semibold">{payment.method}</dd>
        </div>

        <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
          <dt className="text-text-secondary">Inventory Transaction</dt>
          <dd className="flex items-center gap-1">
            <span
              title={result.inventory_txn_id}
              className="text-text font-semibold"
            >
              {result.inventory_txn_no}
            </span>
            <CopyButton
              value={result.inventory_txn_no}
              label="inventory transaction number"
            />
          </dd>
        </div>
      </dl>
    </div>
  );
}
