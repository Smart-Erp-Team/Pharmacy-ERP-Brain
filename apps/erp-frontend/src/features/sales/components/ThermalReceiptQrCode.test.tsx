/** @vitest-environment jsdom */
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { ThermalReceiptLayout } from './ThermalReceiptLayout';

afterEach(() => {
  cleanup();
});

describe('ThermalReceiptLayout QR code rendering', () => {
  it('renders a crisp SVG QR code and caption for sales invoice and return receipts', () => {
    const { rerender } = render(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES INVOICE"
        documentNo="INV-20261224140725-3755B9CE2F66"
        qrValue="INV-20261224140725-3755B9CE2F66"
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

    const qrBlock = screen.getByTestId('thermal-receipt-qr');
    expect(
      within(qrBlock).getByRole('img', {
        name: 'QR code for INV-20261224140725-3755B9CE2F66',
      })
    ).toBeDefined();
    expect(
      within(qrBlock).getByText('Scan invoice code for returns')
    ).toBeDefined();

    rerender(
      <ThermalReceiptLayout
        organizationName="MEDCARE"
        branchLabel="MED-DT"
        receiptType="SALES RETURN RECEIPT"
        documentNo="RET-20261224-0009"
        qrValue="RET-20261224-0009"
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

    expect(
      screen.getByRole('img', { name: 'QR code for RET-20261224-0009' })
    ).toBeDefined();
    expect(screen.getByText('Scan return code')).toBeDefined();
  });
});
