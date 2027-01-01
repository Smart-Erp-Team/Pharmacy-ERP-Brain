import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { ThermalReceiptBarcode } from './ThermalReceiptBarcode';

export type ThermalReceiptType =
  'SALES RECEIPT' | 'SALES INVOICE' | 'SALES RETURN RECEIPT';

export interface ThermalReceiptItem {
  readonly key: string;
  readonly name: string;
  readonly qtyText: string;
  readonly unitPriceText?: string;
  readonly lineTotalText: string;
  readonly discountText?: string;
  readonly taxText?: string;
  readonly subText?: string;
}

export interface ThermalReceiptRow {
  readonly label: string;
  readonly value: string;
  readonly emphasize?: boolean;
}

export interface ThermalReceiptLayoutProps {
  organizationName?: string | null;
  branchLabel?: string | null;
  receiptType: ThermalReceiptType;
  documentNo: string;
  originalInvoiceNo?: string;
  dateLabel: string;
  items: readonly ThermalReceiptItem[];
  totals: readonly ThermalReceiptRow[];
  metaRows?: readonly ThermalReceiptRow[];
  barcodeValue?: string;
  barcodeCaption?: string;
  footerText?: string;
}

export function ThermalReceiptLayout({
  organizationName,
  branchLabel,
  receiptType,
  documentNo,
  originalInvoiceNo,
  dateLabel,
  items,
  totals,
  metaRows = [],
  barcodeValue,
  barcodeCaption,
  footerText = 'Thank you for your visit',
}: ThermalReceiptLayoutProps) {
  const printedAt = formatUtcTimestamp(new Date().toISOString(), '');

  return (
    <div
      data-testid="thermal-receipt"
      className="thermal-receipt hidden text-black tabular-nums print:block"
    >
      <header className="text-center">
        {organizationName?.trim() ? (
          <p className="thermal-store font-bold uppercase">
            {organizationName.trim()}
          </p>
        ) : null}
        {branchLabel?.trim() ? (
          <p className="thermal-sub">{branchLabel.trim()}</p>
        ) : null}
        <p className="thermal-type font-bold uppercase">{receiptType}</p>
        <p className="thermal-doc font-bold">{documentNo}</p>
        {originalInvoiceNo?.trim() ? (
          <p className="thermal-sub">Orig. Invoice: {originalInvoiceNo}</p>
        ) : null}
        <p className="thermal-sub">{dateLabel}</p>
      </header>

      <div className="thermal-divider" />

      <ul className="thermal-items">
        {items.map((item) => (
          <li key={item.key} className="thermal-item">
            <div className="thermal-item-name font-semibold">{item.name}</div>
            <div className="thermal-row">
              <span>
                {item.unitPriceText
                  ? `${item.qtyText} × ${item.unitPriceText}`
                  : item.qtyText}
              </span>
              <span className="font-semibold">{item.lineTotalText}</span>
            </div>
            {item.discountText ? (
              <div className="thermal-sub">Discount: {item.discountText}</div>
            ) : null}
            {item.taxText ? (
              <div className="thermal-sub">Tax: {item.taxText}</div>
            ) : null}
            {item.subText ? (
              <div className="thermal-sub">{item.subText}</div>
            ) : null}
          </li>
        ))}
      </ul>

      <div className="thermal-divider" />

      <div className="thermal-totals">
        {totals.map((row) => (
          <div
            key={row.label}
            className={
              row.emphasize
                ? 'thermal-row thermal-total-main font-bold'
                : 'thermal-row'
            }
          >
            <span>{row.label}</span>
            <span>{row.value}</span>
          </div>
        ))}
      </div>

      {metaRows.length > 0 ? (
        <div className="thermal-meta">
          {metaRows.map((row) => (
            <div key={row.label} className="thermal-row">
              <span>{row.label}</span>
              <span className="font-semibold">{row.value}</span>
            </div>
          ))}
        </div>
      ) : null}

      <div className="thermal-divider" />

      <footer className="text-center">
        {barcodeValue?.trim() ? (
          <ThermalReceiptBarcode
            value={barcodeValue}
            caption={barcodeCaption}
          />
        ) : null}
        <p className="font-semibold">{footerText}</p>
        {printedAt ? <p className="thermal-sub">Printed: {printedAt}</p> : null}
      </footer>
    </div>
  );
}
