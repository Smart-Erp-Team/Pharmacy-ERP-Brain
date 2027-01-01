import { describe, expect, it } from 'vitest';
import type {
  NormalizedCompleteSalesOrderResult,
  NormalizedSalesReturnDetail,
  SalesOrder,
} from '../../../types/api';
import {
  buildCheckoutThermalReceiptProps,
  buildReturnThermalReceiptProps,
} from './thermalReceiptBuilders';

describe('thermalReceiptBuilders', () => {
  it('humanizes payment method on checkout thermal receipts', () => {
    const order: SalesOrder = {
      sales_order_id: 'ord-1',
      organization_id: 'org-1',
      branch_id: 'br-1',
      created_by_employee_id: 'emp-1',
      created_by_employee_name: 'Omar',
      order_no: 'ORD-001',
      channel: 'POS',
      order_status: 'COMPLETED',
      currency_code: 'EGP',
      estimated_subtotal: 100,
      estimated_discount_total: 0,
      estimated_tax_total: 0,
      estimated_grand_total: 100,
      idempotency_key: 'idem-1',
      created_at: '2026-01-15T10:00:00Z',
      completed_at: '2026-01-15T10:01:00Z',
      lines: [
        {
          order_line_id: 'ol-1',
          product_id: 'prod-1',
          product_name: 'Panadol Extra',
          product_sku: 'PAN-1',
          product_uom_id: 'uom-1',
          uom_code: 'BOX',
          entered_qty: 2,
          conversion_snapshot: 1,
          quantity_base: 2,
          unit_price_snapshot: 50,
          discount_amount: 0,
          tax_rate_snapshot: 0,
          tax_amount_snapshot: 0,
          line_total: 100,
        },
      ],
    };

    const result: NormalizedCompleteSalesOrderResult = {
      sales_order_id: 'ord-1',
      order_no: 'ORD-001',
      order_status: 'COMPLETED',
      completed_at: '2026-01-15T10:01:00Z',
      invoice_id: 'inv-1',
      invoice_no: 'INV-001',
      invoice_status: 'ISSUED',
      payment_status: 'PAID',
      currency_code: 'EGP',
      subtotal: 100,
      discount_total: 0,
      tax_total: 0,
      grand_total: 100,
      paid_amount: 100,
      refunded_amount: 0,
      issued_at: '2026-01-15T10:01:00Z',
      inventory_txn_id: 'txn-1',
      inventory_txn_no: 'TXN-001',
      payment: {
        payment_id: 'pay-1',
        organization_id: 'org-1',
        branch_id: 'br-1',
        invoice_id: 'inv-1',
        received_by_employee_id: 'emp-1',
        amount_due: 100,
        cash_tendered_amount: 100,
        change_amount: 0,
        method: 'CASH',
        idempotency_key: 'idem-pay-1',
        paid_at: '2026-01-15T10:01:00Z',
        note: null,
      },
      lines: [
        {
          invoice_line_id: 'il-1',
          source_order_line_id: 'ol-1',
          product_id: 'prod-1',
          product_uom_id: 'uom-1',
          entered_qty: 2,
          conversion_snapshot: 1,
          quantity_base: 2,
          unit_price_snapshot: 50,
          discount_amount: 0,
          tax_rate_snapshot: 0,
          tax_amount: 0,
          net_amount: 100,
          line_total: 100,
          unit_cost_snapshot: 30,
        },
      ],
    };

    const receipt = buildCheckoutThermalReceiptProps(
      order,
      result,
      'MedCare',
      'Main Branch'
    );
    expect(receipt.barcodeValue).toBe('INV-001');
    expect(receipt.barcodeCaption).toBe('Scan to look up invoice');
    expect(receipt.metaRows?.[0]).toEqual({
      label: 'Payment Method',
      value: 'Cash',
    });
  });

  it('humanizes units, return reason, and refund status on return thermal receipts', () => {
    const detail: NormalizedSalesReturnDetail = {
      return_id: 'ret-1',
      organization_id: 'org-1',
      branch_id: 'br-1',
      return_no: 'RET-001',
      invoice_id: 'inv-1',
      invoice_no: 'INV-001',
      status: 'POSTED',
      reason_code: 'DAMAGED_PACKAGING',
      refund_status: 'NOT_REFUNDED',
      refund_amount: 50,
      idempotency_key: 'idem-ret-1',
      received_at: '2026-01-15T12:00:00Z',
      received_by_employee_id: 'emp-1',
      received_by_employee_name: 'Omar',
      approved_by_employee_id: null,
      approved_by_employee_name: null,
      refunds: [],
      stock_movements: [],
      lines: [
        {
          return_line_id: 'rl-1',
          invoice_line_id: 'il-1',
          product_id: 'prod-1',
          product_name: 'Aspirin 100mg',
          product_sku: 'ASP-1',
          batch_id: 'bat-1',
          batch_number: 'B-1',
          destination_location_id: 'loc-1',
          destination_location_code: 'SCRAP',
          disposition: 'SCRAP',
          quantity_base: 3,
          refund_amount: 50,
        },
      ],
    };

    const receipt = buildReturnThermalReceiptProps(
      detail,
      'EGP',
      'MedCare',
      'Main Branch'
    );
    expect(receipt.barcodeValue).toBe('RET-001');
    expect(receipt.barcodeCaption).toBe('Scan to look up return');
    expect(receipt.items[0]?.qtyText).toBe('3 units');
    expect(receipt.metaRows?.[0]).toEqual({
      label: 'Return Reason',
      value: 'Damaged Packaging',
    });
    expect(receipt.metaRows?.[1]).toEqual({
      label: 'Refund Status',
      value: 'Pending Refund',
    });
  });
});
