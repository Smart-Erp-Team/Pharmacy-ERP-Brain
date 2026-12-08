import { describe, expect, it } from 'vitest';
import salesInvoiceCompletedFixture from '@contracts/fixtures/sales-invoice-completed.json';
import salesOrderDraftFixture from '@contracts/fixtures/sales-order-draft.json';
import salesReturnFixture from '@contracts/fixtures/sales-return.json';
import { ContractValidationError } from './normalizers';
import {
  ORDER_CHANNELS,
  PAYMENT_METHODS,
  PAYMENT_STATUSES,
  SALES_INVOICE_STATUSES,
  SALES_ORDER_STATUSES,
  SALES_REFUND_STATUSES,
  SALES_RETURN_DISPOSITIONS,
  SALES_RETURN_STATUSES,
  isOrderChannel,
  isPaymentMethod,
  isPaymentStatus,
  isSalesInvoiceStatus,
  isSalesOrderStatus,
  isSalesRefundStatus,
  isSalesReturnDisposition,
  isSalesReturnStatus,
  normalizeCompleteSalesOrderResult,
  normalizeEligibleReturnApprover,
  normalizeSalesInvoice,
  normalizeSalesInvoicesSummary,
  normalizeSalesInvoiceSummary,
  normalizeSalesOrder,
  normalizeSalesOrderSummary,
  normalizeSalesReturn,
  normalizeSalesReturnDetail,
  normalizeSalesReturnSummary,
} from './salesNormalizers';

function expectInvalidResponse(fn: () => unknown, endpoint?: string): void {
  try {
    fn();
    expect.fail('Expected ContractValidationError to be thrown');
  } catch (error: unknown) {
    expect(error).toBeInstanceOf(ContractValidationError);
    if (error instanceof ContractValidationError) {
      expect(error.code).toBe('INVALID_RESPONSE');
      if (endpoint !== undefined) {
        expect(error.endpoint).toBe(endpoint);
      }
    }
  }
}

const VALID_ORDER_SUMMARY = {
  sales_order_id: '22222222-9999-4111-8111-000000000003',
  branch_id: '11111111-2222-4111-8111-000000000001',
  order_no: 'POS-MED-DT-0003',
  channel: 'POS',
  order_status: 'DRAFT',
  currency_code: 'EGP',
  estimated_grand_total: 3432.6,
  line_count: 2,
  created_by_employee_id: '11111111-3333-4111-8111-000000000008',
  created_at: '2026-11-25T14:20:00+00:00',
  completed_at: null,
};

const VALID_COMPLETE_RESULT = {
  sales_order_id: '22222222-9999-4111-8111-000000000001',
  order_no: 'POS-MED-DT-0001',
  order_status: 'COMPLETED',
  completed_at: '2026-11-25T11:30:00+00:00',
  invoice_id: '22222222-aaaa-4111-8111-000000000001',
  invoice_no: 'INV-MED-DT-0001',
  invoice_status: 'ISSUED',
  payment_status: 'PAID',
  currency_code: 'EGP',
  subtotal: 336.0,
  discount_total: 0.0,
  tax_total: 0.0,
  grand_total: 336.0,
  paid_amount: 336.0,
  refunded_amount: 0.0,
  issued_at: '2026-11-25T11:30:00+00:00',
  payment: {
    payment_id: '22222222-cccc-4111-8111-000000000001',
    organization_id: '11111111-1111-4111-8111-111111111101',
    branch_id: '11111111-2222-4111-8111-000000000001',
    invoice_id: '22222222-aaaa-4111-8111-000000000001',
    received_by_employee_id: '11111111-3333-4111-8111-000000000008',
    amount_due: 336.0,
    cash_tendered_amount: 400.0,
    change_amount: 64.0,
    method: 'CASH',
    idempotency_key: 'pos-complete-med-dt-0001',
    paid_at: '2026-11-25T11:30:00+00:00',
    note: 'Full cash POS checkout',
  },
  inventory_txn_id: '22222222-dddd-4111-8111-000000000099',
  inventory_txn_no: 'INV-SALE-0001',
  lines: [
    {
      invoice_line_id: '22222222-bbbb-4111-8111-000000000001',
      source_order_line_id: '22222222-9999-4111-8111-000000000011',
      product_id: '6dbdb1a7-c723-da4c-8e0e-b067c18bc710',
      product_uom_id: 'db06a376-50a7-224c-b9c5-4f342c45debb',
      entered_qty: 2,
      conversion_snapshot: 14,
      quantity_base: 28,
      unit_price_snapshot: 138.0,
      discount_amount: 0.0,
      tax_rate_snapshot: 0.0,
      tax_amount: 0.0,
      net_amount: 276.0,
      line_total: 276.0,
      unit_cost_snapshot: 7.2,
    },
  ],
};

const VALID_INVOICE_SUMMARY = {
  invoice_id: '22222222-aaaa-4111-8111-000000000001',
  branch_id: '11111111-2222-4111-8111-000000000001',
  sales_order_id: '22222222-9999-4111-8111-000000000001',
  invoice_no: 'INV-MED-DT-0001',
  status: 'ISSUED',
  currency_code: 'EGP',
  subtotal: 336.0,
  discount_total: 0.0,
  tax_total: 0.0,
  grand_total: 336.0,
  paid_amount: 336.0,
  refunded_amount: 138.0,
  payment_status: 'PARTIALLY_REFUNDED',
  issued_at: '2026-11-25T11:30:00+00:00',
};

const VALID_RETURN_SUMMARY = {
  return_id: '22222222-eeee-4111-8111-000000000001',
  branch_id: '11111111-2222-4111-8111-000000000001',
  invoice_id: '22222222-aaaa-4111-8111-000000000001',
  invoice_no: 'INV-MED-DT-0001',
  return_no: 'RET-MED-DT-0001',
  status: 'POSTED',
  reason_code: 'PATIENT_CHANGED_MIND',
  refund_amount: 138.0,
  refund_status: 'REFUNDED',
  received_by_employee_id: '11111111-3333-4111-8111-000000000008',
  approved_by_employee_id: '11111111-3333-4111-8111-000000000005',
  received_at: '2026-11-25T15:10:00+00:00',
};

const VALID_RETURN_DETAIL = {
  return_id: '22222222-eeee-4111-8111-000000000002',
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_id: '11111111-2222-4111-8111-000000000001',
  invoice_id: '22222222-aaaa-4111-8111-000000000001',
  invoice_no: 'INV-MED-DT-0001',
  return_no: 'RET-MED-DT-0002',
  status: 'POSTED',
  reason_code: 'DAMAGED_PACKAGING',
  received_by_employee_id: '11111111-3333-4111-8111-000000000008',
  received_by_employee_name: 'Youssef Adel',
  approved_by_employee_id: null,
  approved_by_employee_name: null,
  refund_amount: 60.0,
  refund_status: 'REFUNDED',
  idempotency_key: 'pos-return-med-dt-0002',
  received_at: '2026-11-25T16:00:00+00:00',
  lines: [
    {
      return_line_id: '22222222-eeee-4111-8111-000000000021',
      invoice_line_id: '22222222-bbbb-4111-8111-000000000002',
      product_id: '686a214e-cbab-394b-b9df-8be2d07f6da2',
      product_sku: 'MED-PAN-500X',
      product_name: 'Panadol Extra Advance 500mg',
      batch_id: '7a8b9c0d-1e2f-5a3b-8c4d-5e6f7a8b9c0d',
      batch_number: 'MEDCARE-LOT-2601',
      destination_location_id: '694cb9a9-c19d-3c46-be41-a7fc76fcdc9f',
      destination_location_code: 'MAIN-SCRAP',
      quantity_base: 24,
      refund_amount: 60.0,
      disposition: 'SCRAP',
    },
  ],
  stock_movements: [
    {
      inventory_txn_id: '22222222-dddd-4111-8111-000000000010',
      transaction_no: 'INV-RET-IN-0002',
      transaction_type: 'SALES_RETURN_IN',
      status: 'POSTED',
      posted_at: '2026-11-25T16:00:00+00:00',
    },
    {
      inventory_txn_id: '22222222-dddd-4111-8111-000000000011',
      transaction_no: 'INV-SCRAP-OUT-0002',
      transaction_type: 'SCRAP_OUT',
      status: 'POSTED',
      posted_at: '2026-11-25T16:00:00+00:00',
    },
  ],
  refunds: [
    {
      refund_id: '22222222-ffff-4111-8111-000000000002',
      processed_by_employee_id: '11111111-3333-4111-8111-000000000008',
      processed_by_employee_name: 'Youssef Adel',
      amount: 60.0,
      method: 'CASH',
      refunded_at: '2026-11-25T16:00:00+00:00',
    },
  ],
};

describe('Stage 2 Sales closed vocabularies & predicates', () => {
  it('validates SALES_ORDER_STATUSES, PAYMENT_STATUSES, PAYMENT_METHODS, and SALES_RETURN_DISPOSITIONS', () => {
    expect(SALES_ORDER_STATUSES).toEqual(['DRAFT', 'COMPLETED', 'CANCELLED']);
    for (const status of SALES_ORDER_STATUSES) {
      expect(isSalesOrderStatus(status)).toBe(true);
    }
    expect(isSalesOrderStatus('draft')).toBe(false);
    expect(isSalesOrderStatus(0)).toBe(false);

    expect(PAYMENT_STATUSES).toEqual([
      'PAID',
      'PARTIALLY_REFUNDED',
      'REFUNDED',
    ]);
    for (const status of PAYMENT_STATUSES) {
      expect(isPaymentStatus(status)).toBe(true);
    }
    expect(isPaymentStatus('UNPAID')).toBe(false);

    expect(PAYMENT_METHODS).toEqual(['CASH']);
    expect(isPaymentMethod('CASH')).toBe(true);
    expect(isPaymentMethod('CARD')).toBe(false);

    expect(SALES_RETURN_DISPOSITIONS).toEqual([
      'RESTOCK',
      'QUARANTINE',
      'SCRAP',
    ]);
    for (const disposition of SALES_RETURN_DISPOSITIONS) {
      expect(isSalesReturnDisposition(disposition)).toBe(true);
    }
    expect(isSalesReturnDisposition('DAMAGED')).toBe(false);

    expect(ORDER_CHANNELS).toEqual(['POS']);
    expect(isOrderChannel('POS')).toBe(true);
    expect(isOrderChannel('ONLINE')).toBe(false);

    expect(SALES_INVOICE_STATUSES).toEqual(['ISSUED']);
    expect(isSalesInvoiceStatus('ISSUED')).toBe(true);
    expect(isSalesInvoiceStatus('VOID')).toBe(false);

    expect(SALES_RETURN_STATUSES).toEqual(['DRAFT', 'POSTED', 'CANCELLED']);
    for (const status of SALES_RETURN_STATUSES) {
      expect(isSalesReturnStatus(status)).toBe(true);
    }

    expect(SALES_REFUND_STATUSES).toEqual([
      'NOT_REFUNDED',
      'PARTIALLY_REFUNDED',
      'REFUNDED',
    ]);
    for (const status of SALES_REFUND_STATUSES) {
      expect(isSalesRefundStatus(status)).toBe(true);
    }
  });
});

describe('normalizeSalesOrder & normalizeSalesOrderSummary', () => {
  it('normalizes valid SalesOrderDto and SalesOrderSummaryDto payloads', () => {
    const order = normalizeSalesOrder(salesOrderDraftFixture, '/sales-orders');
    expect(order.order_no).toBe('POS-MED-DT-0003');
    expect(order.order_status).toBe('DRAFT');
    expect(order.estimated_grand_total).toBe(3432.6);
    expect(order.completed_at).toBeNull();
    expect(order.lines).toHaveLength(2);
    expect(order.lines[1]?.tax_amount_snapshot).toBe(404.6);

    const summary = normalizeSalesOrderSummary(
      VALID_ORDER_SUMMARY,
      '/sales-orders'
    );
    expect(summary.line_count).toBe(2);
    expect(summary.estimated_grand_total).toBe(3432.6);
  });

  it('rejects string decimals, non-integer line_count, invalid enums, and missing fields', () => {
    expectInvalidResponse(
      () =>
        normalizeSalesOrder(
          {
            ...salesOrderDraftFixture,
            estimated_grand_total: '3432.60',
          },
          '/sales-orders'
        ),
      '/sales-orders'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesOrder(
          {
            ...salesOrderDraftFixture,
            lines: [
              {
                ...salesOrderDraftFixture.lines[0],
                entered_qty: '1',
              },
            ],
          },
          '/sales-orders'
        ),
      '/sales-orders'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesOrderSummary(
          {
            ...VALID_ORDER_SUMMARY,
            line_count: 1.5,
          },
          '/sales-orders'
        ),
      '/sales-orders'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesOrderSummary(
          {
            ...VALID_ORDER_SUMMARY,
            order_status: 'PENDING',
          },
          '/sales-orders'
        ),
      '/sales-orders'
    );
  });
});

describe('normalizeCompleteSalesOrderResult', () => {
  it('normalizes atomic checkout result with payment and completed lines', () => {
    const result = normalizeCompleteSalesOrderResult(
      VALID_COMPLETE_RESULT,
      '/sales-orders/1/complete'
    );
    expect(result.order_status).toBe('COMPLETED');
    expect(result.invoice_status).toBe('ISSUED');
    expect(result.payment_status).toBe('PAID');
    expect(result.payment.cash_tendered_amount).toBe(400.0);
    expect(result.payment.change_amount).toBe(64.0);
    expect(result.lines).toHaveLength(1);
    expect(result.lines[0]?.unit_cost_snapshot).toBe(7.2);
  });

  it('rejects missing payment, missing inventory_txn_id, or string decimals', () => {
    const endpoint = '/sales-orders/1/complete';
    expectInvalidResponse(
      () =>
        normalizeCompleteSalesOrderResult(
          { ...VALID_COMPLETE_RESULT, payment: null },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCompleteSalesOrderResult(
          { ...VALID_COMPLETE_RESULT, inventory_txn_id: '' },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCompleteSalesOrderResult(
          {
            ...VALID_COMPLETE_RESULT,
            payment: {
              ...VALID_COMPLETE_RESULT.payment,
              change_amount: '64.00',
            },
          },
          endpoint
        ),
      endpoint
    );
  });
});

describe('normalizeSalesInvoice & normalizeSalesInvoiceSummary', () => {
  it('normalizes issued invoices including historical null snapshots and refunds', () => {
    const invoice = normalizeSalesInvoice(
      {
        ...salesInvoiceCompletedFixture,
        lines: [
          {
            ...salesInvoiceCompletedFixture.lines[0],
            product_sku: null,
            product_name: null,
            uom_code: null,
          },
        ],
        refunds: [
          {
            refund_id: '22222222-ffff-4111-8111-000000000001',
            sales_return_id: '22222222-eeee-4111-8111-000000000001',
            processed_by_employee_id: '11111111-3333-4111-8111-000000000008',
            processed_by_employee_name: null,
            amount: 138.0,
            method: 'CASH',
            refunded_at: '2026-11-25T15:10:00+00:00',
          },
        ],
      },
      '/sales-invoices/1'
    );
    expect(invoice.invoice_no).toBe('INV-MED-DT-0001');
    expect(invoice.lines[0]?.product_name).toBeNull();
    expect(invoice.refunds[0]?.amount).toBe(138.0);

    const summary = normalizeSalesInvoiceSummary(
      VALID_INVOICE_SUMMARY,
      '/sales-invoices'
    );
    expect(summary.payment_status).toBe('PARTIALLY_REFUNDED');
    expect(summary.refunded_amount).toBe(138.0);
  });

  it('rejects string decimals or missing required settlement fields', () => {
    expectInvalidResponse(
      () =>
        normalizeSalesInvoice(
          { ...salesInvoiceCompletedFixture, paid_amount: '336.00' },
          '/sales-invoices/1'
        ),
      '/sales-invoices/1'
    );
    expectInvalidResponse(
      () =>
        normalizeSalesInvoiceSummary(
          { ...VALID_INVOICE_SUMMARY, payment_status: 'VOID' },
          '/sales-invoices'
        ),
      '/sales-invoices'
    );
  });
});

describe('normalizeSalesReturn, normalizeSalesReturnSummary & normalizeSalesReturnDetail', () => {
  it('normalizes POST return with refund object and with explicit null refund (issue_cash_refund: false)', () => {
    const refunded = normalizeSalesReturn(salesReturnFixture, '/sales-returns');
    expect(refunded.return_no).toBe('RET-MED-DT-0001');
    expect(refunded.refund?.amount).toBe(138.0);
    expect(refunded.lines[0]?.disposition).toBe('RESTOCK');

    const nonCashRefund = normalizeSalesReturn(
      {
        ...salesReturnFixture,
        refund_amount: 0,
        refund_status: 'NOT_REFUNDED',
        refund: null,
      },
      '/sales-returns'
    );
    expect(nonCashRefund.refund).toBeNull();
    expect(nonCashRefund.refund_status).toBe('NOT_REFUNDED');
  });

  it('normalizes return summary and return detail including dual SCRAP stock movements', () => {
    const summary = normalizeSalesReturnSummary(
      VALID_RETURN_SUMMARY,
      '/sales-returns'
    );
    expect(summary.invoice_no).toBe('INV-MED-DT-0001');
    expect(summary.refund_amount).toBe(138.0);

    const detail = normalizeSalesReturnDetail(
      VALID_RETURN_DETAIL,
      '/sales-returns/2'
    );
    expect(detail.stock_movements).toHaveLength(2);
    expect(detail.stock_movements[0]?.transaction_type).toBe('SALES_RETURN_IN');
    expect(detail.stock_movements[1]?.transaction_type).toBe('SCRAP_OUT');
    expect(detail.refunds).toHaveLength(1);
  });

  it('rejects omitted refund key, string decimals, invalid dispositions, and invalid stock movement types', () => {
    const { refund: _omittedRefund, ...withoutRefundKey } = salesReturnFixture;
    void _omittedRefund;
    expectInvalidResponse(
      () => normalizeSalesReturn(withoutRefundKey, '/sales-returns'),
      '/sales-returns'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesReturn(
          {
            ...salesReturnFixture,
            lines: [
              {
                ...salesReturnFixture.lines[0],
                quantity_base: '14',
              },
            ],
          },
          '/sales-returns'
        ),
      '/sales-returns'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesReturnDetail(
          {
            ...VALID_RETURN_DETAIL,
            stock_movements: [
              {
                ...VALID_RETURN_DETAIL.stock_movements[0],
                transaction_type: 'UNKNOWN_TXN',
              },
            ],
          },
          '/sales-returns/2'
        ),
      '/sales-returns/2'
    );
  });
});

describe('normalizeEligibleReturnApprover & normalizeSalesInvoicesSummary', () => {
  const validApprover = {
    employee_id: '11111111-3333-4111-8111-000000000003',
    full_name: 'Karim Hassan',
    role: 'Pharmacist',
    job_title: 'Dispensing Pharmacist',
  };

  const validInvoicesSummary = {
    currency_code: 'EGP',
    invoice_count: 5,
    gross_sales: 1250.5,
    total_subtotal: 1180.0,
    total_discount: 10.0,
    total_tax: 80.5,
    total_paid: 1250.5,
    total_refunded: 276.0,
    net_sales: 974.5,
    returns_count: 2,
    pending_refund_returns_count: 1,
    pending_refund_amount: 138.0,
  };

  it('normalizes valid EligibleReturnApproverDto and SalesInvoicesSummaryDto payloads', () => {
    const approver = normalizeEligibleReturnApprover(
      validApprover,
      '/sales-returns/eligible-approvers[0]'
    );
    expect(approver).toEqual(validApprover);

    const summary = normalizeSalesInvoicesSummary(
      validInvoicesSummary,
      '/sales-invoices/summary'
    );
    expect(summary).toEqual(validInvoicesSummary);
  });

  it('rejects malformed EligibleReturnApproverDto payloads (invalid role, empty strings, non-object)', () => {
    expectInvalidResponse(
      () =>
        normalizeEligibleReturnApprover(
          null,
          '/sales-returns/eligible-approvers[0]'
        ),
      '/sales-returns/eligible-approvers[0]'
    );

    expectInvalidResponse(
      () =>
        normalizeEligibleReturnApprover(
          { ...validApprover, role: 'Manager' },
          '/sales-returns/eligible-approvers[0]'
        ),
      '/sales-returns/eligible-approvers[0]'
    );

    expectInvalidResponse(
      () =>
        normalizeEligibleReturnApprover(
          { ...validApprover, full_name: '   ' },
          '/sales-returns/eligible-approvers[0]'
        ),
      '/sales-returns/eligible-approvers[0]'
    );
  });

  it('rejects malformed SalesInvoicesSummaryDto payloads (string decimals, non-integer counts, missing fields)', () => {
    expectInvalidResponse(
      () => normalizeSalesInvoicesSummary([], '/sales-invoices/summary'),
      '/sales-invoices/summary'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesInvoicesSummary(
          { ...validInvoicesSummary, net_sales: '974.50' },
          '/sales-invoices/summary'
        ),
      '/sales-invoices/summary'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesInvoicesSummary(
          { ...validInvoicesSummary, invoice_count: 2.5 },
          '/sales-invoices/summary'
        ),
      '/sales-invoices/summary'
    );

    expectInvalidResponse(
      () =>
        normalizeSalesInvoicesSummary(
          { ...validInvoicesSummary, pending_refund_returns_count: '1' },
          '/sales-invoices/summary'
        ),
      '/sales-invoices/summary'
    );
  });
});
