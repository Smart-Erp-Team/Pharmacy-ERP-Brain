import { describe, expect, it } from 'vitest';
import {
  extractBarcodeSearchTerm,
  normalizeCatalogBarcodeInput,
  parseGs1Barcode,
} from './gs1Parser';

describe('gs1Parser', () => {
  it('parses parenthesized GS1 DataMatrix strings with AI (01), (17), (10), and (21)', () => {
    const parsed = parseGs1Barcode(
      '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601(21)SER1001'
    );

    expect(parsed).toEqual({
      raw: '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601(21)SER1001',
      gtin14: '06221001000019',
      ean13: '6221001000019',
      batchNumber: 'MEDCARE-LOT-2601',
      expiresOn: '2027-12-31',
      serial: 'SER1001',
      isGs1: true,
    });
  });

  it('parses raw FNC1/GS1 scanner payloads with symbology identifiers and AI (11) skipping', () => {
    const raw = ']d20106221001000019112601011728020010LOT-28B\u001d21SER999';
    const parsed = parseGs1Barcode(raw);

    expect(parsed).toEqual({
      raw,
      gtin14: '06221001000019',
      ean13: '6221001000019',
      batchNumber: 'LOT-28B',
      expiresOn: '2028-02-29',
      serial: 'SER999',
      isGs1: true,
    });
  });

  it('handles YYMM00 end-of-month expiry and rejects invalid calendar dates', () => {
    expect(parseGs1Barcode('(01)06221001000019(17)270200').expiresOn).toBe(
      '2027-02-28'
    );
    expect(
      parseGs1Barcode('(01)06221001000019(17)271301').expiresOn
    ).toBeNull();
    expect(
      parseGs1Barcode('(01)06221001000019(17)270230').expiresOn
    ).toBeNull();
  });

  it('preserves GTIN-14 without deriving EAN-13 when leading indicator is non-zero', () => {
    const parsed = parseGs1Barcode('16221001000019');
    expect(parsed).toEqual({
      raw: '16221001000019',
      gtin14: '16221001000019',
      ean13: null,
      batchNumber: null,
      expiresOn: null,
      serial: null,
      isGs1: false,
    });
  });

  it('parses plain GTIN-14 and EAN-13 with isGs1 = false and leaves plain text untouched', () => {
    expect(parseGs1Barcode('06221001000019')).toMatchObject({
      gtin14: '06221001000019',
      ean13: '6221001000019',
      isGs1: false,
    });
    expect(parseGs1Barcode('6221001000019')).toMatchObject({
      gtin14: '06221001000019',
      ean13: '6221001000019',
      isGs1: false,
    });
    expect(parseGs1Barcode('Panadol Extra')).toEqual({
      raw: 'Panadol Extra',
      gtin14: null,
      ean13: null,
      batchNumber: null,
      expiresOn: null,
      serial: null,
      isGs1: false,
    });
  });

  it('extracts backend search term ean13 ?? gtin14 ?? batchNumber for GS1/GTIN-14 only', () => {
    expect(
      extractBarcodeSearchTerm(
        '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601'
      )
    ).toBe('6221001000019');
    expect(extractBarcodeSearchTerm('(01)16221001000019(10)LOT-CASE')).toBe(
      '16221001000019'
    );
    expect(extractBarcodeSearchTerm('(10)ONLY-BATCH-99')).toBe('ONLY-BATCH-99');
    expect(extractBarcodeSearchTerm('06221001000019')).toBe('6221001000019');
    expect(extractBarcodeSearchTerm('Augmentin 1g')).toBe('Augmentin 1g');
    expect(extractBarcodeSearchTerm('   ')).toBe('');
  });

  it('normalizes catalog barcodes so raw GS1 strings are never stored verbatim', () => {
    expect(
      normalizeCatalogBarcodeInput(
        '(01)06221001000019(17)271231(10)MEDCARE-LOT-2601(21)SER1001'
      )
    ).toBe('6221001000019');
    expect(normalizeCatalogBarcodeInput('16221001000019')).toBe(
      '16221001000019'
    );
    expect(normalizeCatalogBarcodeInput('  (10)BATCH-ONLY  ')).toBe('');
    expect(normalizeCatalogBarcodeInput('  CUSTOM-BC-01  ')).toBe(
      'CUSTOM-BC-01'
    );
  });
});
