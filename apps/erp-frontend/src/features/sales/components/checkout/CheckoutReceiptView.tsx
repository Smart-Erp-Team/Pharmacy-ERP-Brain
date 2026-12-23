import { useEffect, useRef } from 'react';
import { CopyButton } from '../../../../components/ui/CopyButton';
import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { useAuth } from '../../../../hooks/useAuth';
import { formatBranchLabel } from '../../../../lib/formatCurrencyAmount';
import {
  getPaymentMethodLabel,
  humanizeEnumCode,
} from '../../../../lib/formatters/enumLabels';
import { useSalesBranches } from '../../hooks/useSalesBranches';
import { SalesPrintButton } from '../SalesPrintButton';
import { ThermalReceiptLayout } from '../ThermalReceiptLayout';
import { buildCheckoutThermalReceiptProps } from '../thermalReceiptBuilders';
import type {
  SalesOrder,
  NormalizedCompleteSalesOrderResult,
} from '../../../../types/api';
import { formatCurrencyAmount } from '../../schemas/salesOrderSchema';

export interface CheckoutReceiptViewProps {
  order: SalesOrder;
  result: NormalizedCompleteSalesOrderResult;
}

export function CheckoutReceiptView({
  result,
  order,
}: CheckoutReceiptViewProps) {
  const { organizationCode } = useAuth();
  const { branches } = useSalesBranches();
  const { currency_code: currency, payment } = result;
  const title = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    title.current?.focus();
  }, []);

  const branch = branches.find((b) => b.branch_id === order.branch_id);
  const receiptProps = buildCheckoutThermalReceiptProps(
    order,
    result,
    organizationCode,
    branch ? formatBranchLabel(branch) : undefined
  );

  return (
    <div
      data-testid="checkout-receipt-view"
      className="sales-document flex flex-col gap-4 tabular-nums"
    >
      <div className="flex flex-col gap-4 print:hidden">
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
          Order <strong className="text-text">{result.order_no}</strong> has
          been settled in full and posted to branch inventory.
        </Alert>

        <dl className="border-border bg-background/50 divide-border text-body divide-y rounded-md border">
          <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
            <dt className="text-text-secondary">Invoice Number</dt>
            <dd className="text-text flex items-center gap-2 font-semibold">
              <span>{result.invoice_no}</span>
              <Badge variant="success">
                {humanizeEnumCode(result.payment_status)}
              </Badge>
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
            <dd className="text-text font-semibold">
              {getPaymentMethodLabel(payment.method)}
            </dd>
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

      <ThermalReceiptLayout {...receiptProps} />
    </div>
  );
}
