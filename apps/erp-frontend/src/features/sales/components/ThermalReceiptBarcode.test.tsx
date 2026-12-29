/** @vitest-environment jsdom */
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { encodeCode128 } from '../../../lib/barcode/code128';
import { ThermalReceiptBarcode } from './ThermalReceiptBarcode';
import { ThermalReceiptLayout } from './ThermalReceiptLayout';

afterEach(() => {
  cleanup();
});

describe('ThermalReceiptBarcode & ThermalReceiptLayout Code 128 rendering', () => {
  it('renders a rectangular black-on-white Code 128 SVG with monospace value and caption for invoice and return numbers', () => {
    const invoiceNo = 'INV-20261224140725-3755B9CE2F66';
    const expectedInvoiceModules = encodeCode128(invoiceNo).totalModules;

    const { rerender } = render(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES INVOICE"
        documentNo={invoiceNo}
        barcodeValue={invoiceNo}
        barcodeCaption="Scan to look up invoice"
        dateLabel="2026-12-24 14:07"
        items={[
          {
            key: '1',
            name: 'Panadol Extra',
            qtyText: '1 BOX',
            lineTotalText: 'EGP 50.00',
          },
        ]}
        totals={[{ label: 'GRAND TOTAL', value: 'EGP 50.00', emphasize: true }]}
      />
    );

    const invoiceBlock = screen.getByTestId('thermal-receipt-barcode');
    const invoiceSvg = within(invoiceBlock).getByRole('img', {
      name: `Code 128 barcode for ${invoiceNo}`,
    });
    expect(invoiceSvg.getAttribute('width')).toBe('100%');
    expect(invoiceSvg.getAttribute('height')).toBe('46');
    expect(invoiceSvg.getAttribute('preserveAspectRatio')).toBe('none');
    expect(invoiceSvg.getAttribute('shape-rendering')).toBe('crispEdges');
    expect(invoiceSvg.getAttribute('viewBox')).toBe(
      `0 0 ${expectedInvoiceModules} 46`
    );
    expect(within(invoiceBlock).getByText(invoiceNo)).toBeDefined();
    expect(
      within(invoiceBlock).getByText('Scan to look up invoice')
    ).toBeDefined();

    const returnNo = 'RET-20261224-0009';
    const expectedReturnModules = encodeCode128(returnNo).totalModules;
    rerender(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES RETURN RECEIPT"
        documentNo={returnNo}
        barcodeValue={returnNo}
        barcodeCaption="Scan to look up return"
        dateLabel="2026-12-24 14:15"
        items={[
          {
            key: '1',
            name: 'Panadol Extra',
            qtyText: '1 units',
            lineTotalText: 'EGP 50.00',
          },
        ]}
        totals={[
          { label: 'TOTAL REFUND', value: 'EGP 50.00', emphasize: true },
        ]}
      />
    );

    const returnBlock = screen.getByTestId('thermal-receipt-barcode');
    const returnSvg = within(returnBlock).getByRole('img', {
      name: `Code 128 barcode for ${returnNo}`,
    });
    expect(returnSvg.getAttribute('shape-rendering')).toBe('crispEdges');
    expect(returnSvg.getAttribute('viewBox')).toBe(
      `0 0 ${expectedReturnModules} 46`
    );
    expect(within(returnBlock).getByText(returnNo)).toBeDefined();
    expect(
      within(returnBlock).getByText('Scan to look up return')
    ).toBeDefined();
  });

  it('omits the barcode when value is blank or contains non-ASCII characters', () => {
    const { rerender } = render(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES INVOICE"
        documentNo="INV-EMPTY"
        barcodeValue="   "
        dateLabel="2026-12-24 14:07"
        items={[]}
        totals={[]}
      />
    );
    expect(screen.queryByTestId('thermal-receipt-barcode')).toBeNull();

    rerender(<ThermalReceiptBarcode value="فاتورة-123" caption="Invalid" />);
    expect(screen.queryByTestId('thermal-receipt-barcode')).toBeNull();
  });
});
