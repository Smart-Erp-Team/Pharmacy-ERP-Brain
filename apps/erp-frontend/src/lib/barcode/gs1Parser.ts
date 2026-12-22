/**
 * Client-side GS1 DataMatrix / GTIN-14 / EAN-13 barcode parser.
 *
 * Supports parenthesized human-readable strings (e.g.
 * `(01)06221001000019(17)271231(10)LOT1(21)SER1`), raw scanner strings with
 * optional symbology identifiers (`]d2`, `]C1`, `]e0`, `]Q3`) and FNC1/`\x1d`
 * group separators, plain 14-digit GTIN-14, and plain 13-digit EAN-13 codes.
 */

export interface ParsedGs1Barcode {
  readonly raw: string;
  readonly gtin14: string | null;
  readonly ean13: string | null;
  readonly batchNumber: string | null;
  readonly expiresOn: string | null;
  readonly serial: string | null;
  readonly isGs1: boolean;
}

const FNC1_SEPARATOR = '\u001D';
const SYMBOLOGY_PREFIX_RE = /^\](?:d2|c1|e0|q3)/i;
const PARENTHESIZED_GS1_RE = /^(?:\(\d{2,4}\)[^()]*)+$/;
const PARENTHESIZED_TOKEN_RE = /\((\d{2,4})\)([^()]*)/g;

function deriveEan13FromGtin14(gtin14: string): string | null {
  return gtin14.startsWith('0') ? gtin14.slice(1) : null;
}

function parseGs1ExpiryDate(yymmdd: string): string | null {
  if (!/^\d{6}$/.test(yymmdd)) {
    return null;
  }
  const year = 2000 + Number(yymmdd.slice(0, 2));
  const month = Number(yymmdd.slice(2, 4));
  const rawDay = Number(yymmdd.slice(4, 6));

  if (month < 1 || month > 12) {
    return null;
  }

  const lastDayOfMonth = new Date(Date.UTC(year, month, 0)).getUTCDate();
  const resolvedDay = rawDay === 0 ? lastDayOfMonth : rawDay;
  if (resolvedDay < 1 || resolvedDay > lastDayOfMonth) {
    return null;
  }

  return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}-${String(resolvedDay).padStart(2, '0')}`;
}

function parseParenthesizedGs1(
  raw: string,
  working: string
): ParsedGs1Barcode | null {
  if (!working.startsWith('(') || !PARENTHESIZED_GS1_RE.test(working)) {
    return null;
  }

  const tokenRegex = new RegExp(PARENTHESIZED_TOKEN_RE.source, 'g');
  let gtin14: string | null = null;
  let ean13: string | null = null;
  let batchNumber: string | null = null;
  let expiresOn: string | null = null;
  let serial: string | null = null;
  let recognizedCount = 0;

  let match = tokenRegex.exec(working);
  while (match !== null) {
    const ai = match[1] ?? '';
    const value = (match[2] ?? '').trim();
    if (ai === '01' && /^\d{14}$/.test(value)) {
      gtin14 = value;
      ean13 = deriveEan13FromGtin14(value);
      recognizedCount += 1;
    } else if (ai === '17' && /^\d{6}$/.test(value)) {
      expiresOn = parseGs1ExpiryDate(value);
      recognizedCount += 1;
    } else if (ai === '10' && value.length > 0) {
      batchNumber = value;
      recognizedCount += 1;
    } else if (ai === '21' && value.length > 0) {
      serial = value;
      recognizedCount += 1;
    }
    match = tokenRegex.exec(working);
  }

  if (recognizedCount === 0) {
    return null;
  }

  return {
    raw,
    gtin14,
    ean13,
    batchNumber,
    expiresOn,
    serial,
    isGs1: true,
  };
}

function parseRawGs1(
  raw: string,
  working: string,
  hasSymbologyPrefix: boolean
): ParsedGs1Barcode | null {
  const looksLikeRawGs1 =
    hasSymbologyPrefix ||
    working.includes(FNC1_SEPARATOR) ||
    (working.length >= 16 && /^01\d{14}/.test(working));

  if (!looksLikeRawGs1) {
    return null;
  }

  let gtin14: string | null = null;
  let ean13: string | null = null;
  let batchNumber: string | null = null;
  let expiresOn: string | null = null;
  let serial: string | null = null;
  let recognizedCount = 0;

  let pos = 0;
  while (pos < working.length) {
    while (pos < working.length && working[pos] === FNC1_SEPARATOR) {
      pos += 1;
    }
    if (pos + 2 > working.length) {
      break;
    }

    const ai = working.slice(pos, pos + 2);
    if (ai === '01') {
      const candidate = working.slice(pos + 2, pos + 16);
      if (candidate.length === 14 && /^\d{14}$/.test(candidate)) {
        gtin14 = candidate;
        ean13 = deriveEan13FromGtin14(candidate);
        recognizedCount += 1;
        pos += 16;
        continue;
      }
      break;
    }

    if (ai === '17') {
      const candidate = working.slice(pos + 2, pos + 8);
      if (candidate.length === 6 && /^\d{6}$/.test(candidate)) {
        expiresOn = parseGs1ExpiryDate(candidate);
        recognizedCount += 1;
        pos += 8;
        continue;
      }
      break;
    }

    if (ai === '11' || ai === '13' || ai === '15') {
      const candidate = working.slice(pos + 2, pos + 8);
      if (candidate.length === 6 && /^\d{6}$/.test(candidate)) {
        pos += 8;
        continue;
      }
      break;
    }

    if (ai === '10' || ai === '21') {
      const sepIndex = working.indexOf(FNC1_SEPARATOR, pos + 2);
      const valueEnd = sepIndex === -1 ? working.length : sepIndex;
      const value = working.slice(pos + 2, valueEnd).trim();
      if (value.length > 0) {
        if (ai === '10') {
          batchNumber = value;
        } else {
          serial = value;
        }
        recognizedCount += 1;
      }
      pos = sepIndex === -1 ? working.length : sepIndex + 1;
      continue;
    }

    break;
  }

  if (recognizedCount === 0) {
    return null;
  }

  return {
    raw,
    gtin14,
    ean13,
    batchNumber,
    expiresOn,
    serial,
    isGs1: true,
  };
}

export function parseGs1Barcode(rawCode: string): ParsedGs1Barcode {
  const trimmed = rawCode.trim();
  const prefixMatch = SYMBOLOGY_PREFIX_RE.exec(trimmed);
  const hasSymbologyPrefix = prefixMatch !== null;
  const working = hasSymbologyPrefix
    ? trimmed.slice(prefixMatch[0].length)
    : trimmed;

  const parenthesized = parseParenthesizedGs1(trimmed, working);
  if (parenthesized) {
    return parenthesized;
  }

  const rawGs1 = parseRawGs1(trimmed, working, hasSymbologyPrefix);
  if (rawGs1) {
    return rawGs1;
  }

  if (/^\d{14}$/.test(working)) {
    return {
      raw: trimmed,
      gtin14: working,
      ean13: deriveEan13FromGtin14(working),
      batchNumber: null,
      expiresOn: null,
      serial: null,
      isGs1: false,
    };
  }

  if (/^\d{13}$/.test(working)) {
    return {
      raw: trimmed,
      gtin14: `0${working}`,
      ean13: working,
      batchNumber: null,
      expiresOn: null,
      serial: null,
      isGs1: false,
    };
  }

  return {
    raw: trimmed,
    gtin14: null,
    ean13: null,
    batchNumber: null,
    expiresOn: null,
    serial: null,
    isGs1: false,
  };
}

/**
 * Extracts a backend-searchable identifier (`ean13 ?? gtin14 ?? batchNumber`)
 * from GS1 DataMatrix or GTIN-14 payloads while leaving normal text searches
 * untouched.
 */
export function extractBarcodeSearchTerm(input: string): string {
  const trimmed = input.trim();
  if (!trimmed) {
    return '';
  }
  const parsed = parseGs1Barcode(trimmed);
  if (parsed.isGs1 || parsed.gtin14 !== null || parsed.ean13 !== null) {
    return parsed.ean13 ?? parsed.gtin14 ?? parsed.batchNumber ?? trimmed;
  }
  return trimmed;
}

/**
 * Normalizes a catalog barcode input so raw GS1 DataMatrix strings are never
 * stored verbatim; plain barcodes and SKUs are returned trimmed.
 */
export function normalizeCatalogBarcodeInput(input: string): string {
  const trimmed = input.trim();
  if (!trimmed) {
    return '';
  }
  const parsed = parseGs1Barcode(trimmed);
  if (parsed.isGs1) {
    return parsed.ean13 ?? parsed.gtin14 ?? '';
  }
  if (parsed.gtin14 !== null) {
    return parsed.ean13 ?? parsed.gtin14;
  }
  return trimmed;
}
