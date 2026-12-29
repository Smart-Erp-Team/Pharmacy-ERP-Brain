/** @vitest-environment jsdom */
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { ThermalReceiptLayout } from './ThermalReceiptLayout';

afterEach(() => {
  cleanup();
});

describe('ThermalReceiptLayout DataMatrix ECC 200 rendering', () => {
  it('renders a crisp black-on-white SVG DataMatrix with exact invoice and return numbers', () => {
    const invoiceNo = 'INV-20261224140725-3755B9CE2F66';
    const { rerender } = render(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES INVOICE"
        documentNo={invoiceNo}
        qrValue={invoiceNo}
        qrCaption="Scan invoice code for returns"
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

    const invoiceBlock = screen.getByTestId('thermal-receipt-datamatrix');
    const invoiceSvg = within(invoiceBlock).getByRole('img', {
      name: `DataMatrix barcode for ${invoiceNo}`,
    });
    expect(invoiceSvg.getAttribute('shape-rendering')).toBe('crispEdges');
    // 20×20 symbol + 2-module quiet zone on each side = 24×24 viewBox
    expect(invoiceSvg.getAttribute('viewBox')).toBe('0 0 24 24');
    expect(
      within(invoiceBlock).getByText('Scan invoice code for returns')
    ).toBeDefined();

    const returnNo = 'RET-20261224-0009';
    rerender(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES RETURN RECEIPT"
        documentNo={returnNo}
        qrValue={returnNo}
        qrCaption="Scan return code"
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

    const returnBlock = screen.getByTestId('thermal-receipt-datamatrix');
    const returnSvg = within(returnBlock).getByRole('img', {
      name: `DataMatrix barcode for ${returnNo}`,
    });
    expect(returnSvg.getAttribute('shape-rendering')).toBe('crispEdges');
    // 16×16 symbol + 2-module quiet zone on each side = 20×20 viewBox
    expect(returnSvg.getAttribute('viewBox')).toBe('0 0 20 20');
    expect(within(returnBlock).getByText('Scan return code')).toBeDefined();
  });

  it('omits the DataMatrix when value is blank', () => {
    render(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES INVOICE"
        documentNo="INV-EMPTY"
        qrValue="   "
        dateLabel="2026-12-24 14:07"
        items={[]}
        totals={[]}
      />
    );
    expect(screen.queryByTestId('thermal-receipt-datamatrix')).toBeNull();
  });
});
