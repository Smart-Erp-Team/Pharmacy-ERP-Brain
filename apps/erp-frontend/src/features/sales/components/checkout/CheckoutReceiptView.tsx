import { useEffect, useRef } from 'react';
import { Button } from '../../../../components/ui/Button';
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
import { isEditableKeyboardTarget } from '../../schemas/checkoutSchema';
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
  onNewSale?: () => void;
}

export function CheckoutReceiptView({
  result,
  order,
  onNewSale,
}: CheckoutReceiptViewProps) {
  const { organizationCode } = useAuth();
  const { branches } = useSalesBranches();
  const { currency_code: currency, payment } = result;
  const title = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    title.current?.focus();
  }, []);

  useEffect(() => {
    if (!onNewSale) return undefined;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (
        event.key !== 'Enter' ||
        event.ctrlKey ||
        event.altKey ||
        event.metaKey
      ) {
        return;
      }
      const target = event.target;
      if (
        isEditableKeyboardTarget(target) ||
        isEditableKeyboardTarget(document.activeElement) ||
        (target instanceof HTMLElement &&
          (target.tagName === 'BUTTON' ||
            target.tagName === 'A' ||
            target.closest('button,a')))
      ) {
        return;
      }
      event.preventDefault();
      onNewSale();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [onNewSale]);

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
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 ref={title} tabIndex={-1} className="text-title">
            Sales Receipt
          </h2>
          <div className="flex items-center gap-2">
            <SalesPrintButton documentName="Receipt" />
            {onNewSale ? (
              <Button variant="primary" onClick={onNewSale}>
                New Sale (Enter)
              </Button>
            ) : null}
          </div>
        </div>
        <Alert variant="success" title="Sale completed">
          Order <strong className="text-text">{result.order_no}</strong> has
          been paid in full and deducted from branch stock.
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
            <dt className="text-text-secondary">Amount Received</dt>
            <dd className="text-text font-semibold">
              {formatCurrencyAmount(payment.cash_tendered_amount, currency)}
            </dd>
          </div>
          <div className="flex items-center justify-between gap-4 px-3.5 py-2.5">
            <dt className="text-text-secondary">Change to Return</dt>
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
        </dl>

        <details className="border-border bg-background/40 text-caption rounded-md border px-3.5 py-2">
          <summary className="text-text-secondary cursor-pointer font-medium">
            Technical reference
          </summary>
          <div className="mt-2 flex items-center justify-between gap-2">
            <span className="text-text-muted">Stock Entry</span>
            <div className="flex items-center gap-1">
              <span
                title={result.inventory_txn_id}
                className="text-text font-mono font-semibold"
              >
                {result.inventory_txn_no}
              </span>
              <CopyButton
                value={result.inventory_txn_no}
                label="stock entry number"
              />
            </div>
          </div>
        </details>
      </div>

      <ThermalReceiptLayout {...receiptProps} />
    </div>
  );
}
