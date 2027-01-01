import { formatUtcTimestamp } from '../../../lib/dateUtils';
import {
  getPaymentMethodLabel,
  humanizeEnumCode,
} from '../../../lib/formatters/enumLabels';
import type {
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesInvoice,
  NormalizedSalesReturnDetail,
  SalesOrder,
} from '../../../types/api';
import { formatNumericQty } from './invoices/invoiceFormatters';
import {
  formatDateTime,
  formatQuantityValue,
  formatReturnInvoiceLabel,
} from './returns/returnDisplay';
import {
  formatCurrencyAmount,
  formatQuantityDisplay,
} from '../schemas/salesOrderSchema';
import type {
  ThermalReceiptItem,
  ThermalReceiptLayoutProps,
  ThermalReceiptRow,
} from './ThermalReceiptLayout';

function buildSaleTotals(
  subtotal: number,
  discountTotal: number,
  taxTotal: number,
  grandTotal: number,
  currency: string
): ThermalReceiptRow[] {
  return [
    { label: 'Subtotal', value: formatCurrencyAmount(subtotal, currency) },
    ...(discountTotal > 0
      ? [
          {
            label: 'Discount',
            value: formatCurrencyAmount(discountTotal, currency),
          },
        ]
      : []),
    ...(taxTotal > 0
      ? [{ label: 'Tax', value: formatCurrencyAmount(taxTotal, currency) }]
      : []),
    {
      label: 'GRAND TOTAL',
      value: formatCurrencyAmount(grandTotal, currency),
      emphasize: true,
    },
  ];
}

export function buildCheckoutThermalReceiptProps(
  order: SalesOrder,
  result: NormalizedCompleteSalesOrderResult,
  organizationName: string | null | undefined,
  branchLabel: string | undefined
): ThermalReceiptLayoutProps {
  const { currency_code: currency, payment } = result;
  const byId = new Map(order.lines.map((line) => [line.order_line_id, line]));
  const items: ThermalReceiptItem[] = result.lines.map((line) => {
    const source = byId.get(line.source_order_line_id);
    const product = source?.product_id === line.product_id ? source : undefined;
    const unit =
      product?.product_uom_id === line.product_uom_id
        ? product.uom_code?.trim() || 'Unit'
        : 'Unit';
    return {
      key: line.invoice_line_id,
      name:
        product?.product_name?.trim() || product?.product_sku?.trim() || 'Item',
      qtyText: `${formatQuantityDisplay(line.entered_qty)} ${unit}`,
      unitPriceText: formatCurrencyAmount(
        line.unit_price_snapshot,
        currency,
        'unit'
      ),
      lineTotalText: formatCurrencyAmount(line.line_total, currency),
      discountText:
        line.discount_amount > 0
          ? formatCurrencyAmount(line.discount_amount, currency)
          : undefined,
      taxText:
        line.tax_amount > 0
          ? formatCurrencyAmount(line.tax_amount, currency)
          : undefined,
    };
  });
  return {
    organizationName,
    branchLabel,
    receiptType: 'SALES RECEIPT',
    documentNo: result.invoice_no,
    barcodeValue: result.invoice_no,
    barcodeCaption: 'Scan to look up invoice',
    dateLabel: formatUtcTimestamp(result.issued_at),
    items,
    totals: buildSaleTotals(
      result.subtotal,
      result.discount_total,
      result.tax_total,
      result.grand_total,
      currency
    ),
    metaRows: [
      { label: 'Payment Method', value: getPaymentMethodLabel(payment.method) },
      {
        label: 'Cash Paid',
        value: formatCurrencyAmount(payment.cash_tendered_amount, currency),
      },
      ...(payment.change_amount > 0
        ? [
            {
              label: 'Change',
              value: formatCurrencyAmount(payment.change_amount, currency),
            },
          ]
        : []),
    ],
  };
}

export function buildInvoiceThermalReceiptProps(
  invoice: NormalizedSalesInvoice,
  organizationName: string | null | undefined,
  branchLabel: string
): ThermalReceiptLayoutProps {
  const currency = invoice.currency_code;
  const items: ThermalReceiptItem[] = invoice.lines.map((line) => ({
    key: line.invoice_line_id,
    name: line.product_name?.trim() || line.product_sku?.trim() || 'Item',
    qtyText: `${formatNumericQty(line.entered_qty)} ${line.uom_code?.trim() || 'Unit'}`,
    unitPriceText: formatCurrencyAmount(
      line.unit_price_snapshot,
      currency,
      'unit'
    ),
    lineTotalText: formatCurrencyAmount(line.line_total, currency),
    discountText:
      line.discount_amount > 0
        ? formatCurrencyAmount(line.discount_amount, currency)
        : undefined,
    taxText:
      line.tax_amount > 0
        ? formatCurrencyAmount(line.tax_amount, currency)
        : undefined,
  }));
  const latestPayment = invoice.payments[invoice.payments.length - 1];
  const changeTotal = invoice.payments.reduce(
    (sum, payment) => sum + payment.change_amount,
    0
  );
  return {
    organizationName,
    branchLabel,
    receiptType: 'SALES INVOICE',
    documentNo: invoice.invoice_no,
    barcodeValue: invoice.invoice_no,
    barcodeCaption: 'Scan to look up invoice',
    dateLabel: formatUtcTimestamp(invoice.issued_at),
    items,
    totals: buildSaleTotals(
      invoice.subtotal,
      invoice.discount_total,
      invoice.tax_total,
      invoice.grand_total,
      currency
    ),
    metaRows: [
      ...(latestPayment
        ? [
            {
              label: 'Payment Method',
              value: getPaymentMethodLabel(latestPayment.method),
            },
          ]
        : []),
      {
        label: 'Paid Amount',
        value: formatCurrencyAmount(invoice.paid_amount, currency),
      },
      ...(changeTotal > 0
        ? [
            {
              label: 'Change',
              value: formatCurrencyAmount(changeTotal, currency),
            },
          ]
        : []),
      ...(invoice.refunded_amount > 0
        ? [
            {
              label: 'Refunded',
              value: formatCurrencyAmount(invoice.refunded_amount, currency),
            },
          ]
        : []),
    ],
  };
}

export function buildReturnThermalReceiptProps(
  detail: NormalizedSalesReturnDetail,
  currency: string,
  organizationName: string | null | undefined,
  branchLabel: string
): ThermalReceiptLayoutProps {
  const settledRefund = detail.refunds[detail.refunds.length - 1];
  return {
    organizationName,
    branchLabel,
    receiptType: 'SALES RETURN RECEIPT',
    documentNo: detail.return_no,
    barcodeValue: detail.return_no,
    barcodeCaption: 'Scan to look up return',
    originalInvoiceNo: formatReturnInvoiceLabel(detail),
    dateLabel: formatDateTime(detail.received_at),
    items: detail.lines.map((line) => ({
      key: line.return_line_id,
      name: line.product_name?.trim() || line.product_sku?.trim() || 'Item',
      qtyText: `${formatQuantityValue(line.quantity_base)} units`,
      lineTotalText: formatCurrencyAmount(line.refund_amount, currency),
    })),
    totals: [
      {
        label: 'TOTAL REFUND',
        value: formatCurrencyAmount(detail.refund_amount, currency),
        emphasize: true,
      },
    ],
    metaRows: [
      { label: 'Return Reason', value: humanizeEnumCode(detail.reason_code) },
      { label: 'Refund Status', value: humanizeEnumCode(detail.refund_status) },
      ...(settledRefund
        ? [
            {
              label: 'Refunded On',
              value: formatDateTime(settledRefund.refunded_at),
            },
            {
              label: 'Refund Settled',
              value: formatCurrencyAmount(settledRefund.amount, currency),
            },
          ]
        : []),
    ],
  };
}
