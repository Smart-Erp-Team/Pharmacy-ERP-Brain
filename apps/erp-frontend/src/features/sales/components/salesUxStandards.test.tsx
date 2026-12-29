// @vitest-environment jsdom
import { cleanup, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type {
  NormalizedSalesInvoice,
  NormalizedSalesReturnLineDetail,
  SalesOrderLine,
} from '../../../types/api';
import {
  formatNumericQty,
  getInvoiceStatusBadgeVariant,
} from './invoices/invoiceFormatters';
import { OrderLinesReadOnlyTable } from './orders/OrderLinesReadOnlyTable';
import { OrderStatusBadge } from './orders/OrderStatusBadge';
import { QuickPosCartRow } from './orders/QuickPosCartRow';
import { PendingSalesReturn } from './returns/PendingSalesReturn';
import {
  getMovementStatusBadgeVariant,
  getReturnStatusBadgeVariant,
} from './returns/returnDisplay';
import { SalesReturnLinesTable } from './returns/SalesReturnLinesTable';
import { SETTLE_REFUND_CLOUD_TOOLTIP } from '../schemas/settleRefundSchema';

afterEach(() => {
  cleanup();
});

describe('Sales UX standards regressions (SL-01..SL-28)', () => {
  it('maps semantic status badges consistently (SL-04, SL-15)', () => {
    expect(getInvoiceStatusBadgeVariant('ISSUED')).toBe('success');
    expect(getReturnStatusBadgeVariant('POSTED')).toBe('success');
    expect(getReturnStatusBadgeVariant('DRAFT')).toBe('neutral');
    expect(getReturnStatusBadgeVariant('CANCELLED')).toBe('neutral');
    expect(getMovementStatusBadgeVariant('POSTED')).toBe('success');
    expect(getMovementStatusBadgeVariant('DRAFT')).toBe('neutral');
    expect(getMovementStatusBadgeVariant('CANCELLED')).toBe('neutral');

    renderWithProviders(<OrderStatusBadge status="DRAFT" />);
    expect(screen.getByText('Held')).toBeTruthy();
    expect(screen.queryByText('Draft')).toBeNull();
  });

  it('uses plain pharmacy copy and zero raw UUIDs or raw enums (SL-05, SL-06)', () => {
    expect(SETTLE_REFUND_CLOUD_TOOLTIP).toContain('Branch Terminal');
    expect(SETTLE_REFUND_CLOUD_TOOLTIP).not.toContain('BranchLocal');

    const invoice = {
      invoice_id: '11111111-1111-4111-8111-111111111111',
      invoice_no: 'INV-MED-01',
      lines: [],
    } as unknown as NormalizedSalesInvoice;

    renderWithProviders(
      <PendingSalesReturn
        attempt={{
          branchId: '11111111-1111-4111-8111-000000000001',
          operation: 'sales-returns:create',
          entityId: invoice.invoice_id,
          idempotencyKey: 'k1',
          signature: JSON.stringify({
            invoice_id: invoice.invoice_id,
            reason_code: 'DAMAGED_PACKAGING',
            issue_cash_refund: true,
            lines: [
              {
                invoice_line_id: '22222222-2222-4222-8222-222222222222',
                quantity_base: 2,
                disposition: 'RESTOCK',
              },
            ],
          }),
          createdAt: '2026-12-01T00:00:00Z',
        }}
        invoice={invoice}
        error={null}
        busy={false}
        onRetry={vi.fn()}
        onDiscard={vi.fn()}
        onChangeInvoice={vi.fn()}
      />
    );

    expect(screen.getByText(/Damaged Packaging/i)).toBeTruthy();
    expect(screen.getByText(/Return to Shelf/i)).toBeTruthy();
    expect(screen.queryByText(/DAMAGED_PACKAGING|RESTOCK/)).toBeNull();
    expect(
      screen.queryByText(/22222222-2222-4222-8222-222222222222/)
    ).toBeNull();

    cleanup();

    const orderLine: SalesOrderLine = {
      order_line_id: 'ol-1',
      product_id: '33333333-3333-4333-8333-333333333333',
      product_sku: null,
      product_name: null,
      product_uom_id: '44444444-4444-4444-8444-444444444444',
      uom_code: null,
      entered_qty: 2,
      conversion_snapshot: 1,
      quantity_base: 2,
      unit_price_snapshot: 10,
      discount_amount: 0,
      tax_rate_snapshot: 0,
      tax_amount_snapshot: 0,
      line_total: 20,
    };
    const returnLine: NormalizedSalesReturnLineDetail = {
      return_line_id: 'rl-1',
      invoice_line_id: 'il-1',
      product_id: '55555555-5555-4555-8555-555555555555',
      product_sku: null,
      product_name: null,
      batch_id: '66666666-6666-4666-8666-666666666666',
      batch_number: null,
      destination_location_id: '77777777-7777-4777-8777-777777777777',
      destination_location_code: null,
      quantity_base: 1,
      disposition: 'QUARANTINE',
      refund_amount: 10,
    };

    renderWithProviders(
      <>
        <OrderLinesReadOnlyTable lines={[orderLine]} currencyCode="EGP" />
        <SalesReturnLinesTable lines={[returnLine]} currencyCode="EGP" />
      </>
    );

    expect(screen.getByText('Product unavailable')).toBeTruthy();
    expect(screen.getByRole('cell', { name: 'Unit' })).toBeTruthy();
    expect(screen.getByText('Batch unavailable')).toBeTruthy();
    expect(screen.getByText('Location unavailable')).toBeTruthy();
    expect(
      screen.queryByText(
        /33333333-3333|44444444-4444|55555555-5555|66666666-6666|77777777-7777/
      )
    ).toBeNull();
  });

  it('formats quantities with grouping and flags expired GS1 packs in QuickPosCartRow (SL-16, SL-17)', () => {
    expect(formatNumericQty(1250)).toBe('1,250');

    renderWithProviders(
      <ul>
        <QuickPosCartRow
          item={{
            productId: '',
            productUomId: 'uom-1',
            productName: 'Augmentin 1g Film-Coated Tablets',
            uomName: 'BOX',
            sku: 'MED-AUG-1000',
            quantity: 1,
            unitPrice: 138,
          }}
          branchId=""
          businessDate="2026-12-14"
          currencyCode="EGP"
          scanMetadata={{
            format: 'GS1_DATAMATRIX',
            batchNumber: 'LOT-1',
            expiresOn: '2026-12-01',
          }}
          onQuantityChange={vi.fn()}
          onUomChange={vi.fn()}
          onRemove={vi.fn()}
        />
      </ul>
    );

    const expiryBadge = screen.getByText(
      /Expired pack — do not dispense · Exp 01 Dec 2026/i
    );
    expect(expiryBadge).toBeTruthy();
    expect(expiryBadge.className).toContain('bg-danger-soft');
    expect(
      screen.getByText('Augmentin 1g Film-Coated Tablets').getAttribute('title')
    ).toBe('Augmentin 1g Film-Coated Tablets');
    expect(
      screen
        .getByRole('button', { name: /Remove Augmentin/i })
        .getAttribute('title')
    ).toBe('Remove Augmentin 1g Film-Coated Tablets');
  });
});
