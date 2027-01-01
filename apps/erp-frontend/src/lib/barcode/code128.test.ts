import { describe, expect, it } from 'vitest';
import {
  CODE128_CODE_B,
  CODE128_CODE_C,
  CODE128_PATTERNS,
  CODE128_QUIET_ZONE_MODULES,
  CODE128_START_B,
  CODE128_START_C,
  CODE128_STOP,
  code128ToSvgPath,
  encodeCode128,
} from './code128';

const PATTERN_TO_VALUE = new Map<string, number>(
  CODE128_PATTERNS.map((pattern, index) => [pattern, index])
);

function runsFromBinary(binary: string): string {
  const widths: number[] = [];
  let i = 0;
  while (i < binary.length) {
    const bit = binary[i];
    let run = 1;
    while (i + run < binary.length && binary[i + run] === bit) {
      run += 1;
    }
    widths.push(run);
    i += run;
  }
  return widths.join('');
}

/**
 * Independent ISO/IEC 15417 Code 128 decoder operating strictly on the binary
 * module stream (verifying quiet zones, patterns, modulo-103 checksum, and
 * Code Set B / C switching).
 */
function decodeCode128Binary(binary: string): string {
  const qz = '0'.repeat(CODE128_QUIET_ZONE_MODULES);
  expect(binary.startsWith(qz)).toBe(true);
  expect(binary.endsWith(qz)).toBe(true);

  const core = binary.slice(
    CODE128_QUIET_ZONE_MODULES,
    binary.length - CODE128_QUIET_ZONE_MODULES
  );
  expect(core.startsWith('1')).toBe(true);
  expect(core.endsWith('1')).toBe(true);

  const stopBits = core.slice(core.length - 13);
  expect(runsFromBinary(stopBits)).toBe('2331112');

  const bodyBits = core.slice(0, core.length - 13);
  expect(bodyBits.length % 11).toBe(0);

  const values: number[] = [];
  for (let offset = 0; offset < bodyBits.length; offset += 11) {
    const chunk = bodyBits.slice(offset, offset + 11);
    const pattern = runsFromBinary(chunk);
    const symbol = PATTERN_TO_VALUE.get(pattern);
    if (symbol === undefined) {
      throw new Error(
        `Unknown 11-module pattern at offset ${offset}: ${pattern}`
      );
    }
    values.push(symbol);
  }

  expect(values.length).toBeGreaterThanOrEqual(3);
  const start = values[0];
  const check = values[values.length - 1];
  const dataValues = values.slice(1, values.length - 1);

  let weightedSum = start ?? 0;
  for (let pos = 1; pos < values.length - 1; pos += 1) {
    weightedSum += (values[pos] ?? 0) * pos;
  }
  expect(weightedSum % 103).toBe(check);

  let mode: 'B' | 'C' = start === CODE128_START_C ? 'C' : 'B';
  let output = '';
  for (const symbol of dataValues) {
    if (mode === 'B') {
      if (symbol === CODE128_CODE_C) {
        mode = 'C';
      } else {
        output += String.fromCharCode(symbol + 32);
      }
    } else if (symbol === CODE128_CODE_B) {
      mode = 'B';
    } else {
      output += String(symbol).padStart(2, '0');
    }
  }
  return output;
}

describe('ISO/IEC 15417 Code 128 table invariants', () => {
  it('contains 107 unique valid patterns with exact module sums and even bar parity', () => {
    expect(CODE128_PATTERNS).toHaveLength(107);
    expect(new Set(CODE128_PATTERNS).size).toBe(107);

    for (let value = 0; value <= 105; value += 1) {
      const pattern = CODE128_PATTERNS[value] ?? '';
      expect(pattern).toHaveLength(6);
      const widths = [...pattern].map(Number);
      const total = widths.reduce((sum, w) => sum + w, 0);
      const barSum = (widths[0] ?? 0) + (widths[2] ?? 0) + (widths[4] ?? 0);
      expect(total).toBe(11);
      expect(barSum % 2).toBe(0);
    }

    const stopPattern = CODE128_PATTERNS[CODE128_STOP] ?? '';
    expect(stopPattern).toBe('2331112');
    const stopSum = [...stopPattern].map(Number).reduce((s, w) => s + w, 0);
    expect(stopSum).toBe(13);
  });
});

describe('encodeCode128', () => {
  it('computes exact ISO/IEC 15417 modulo-103 checksums for canonical Code B and Code C examples', () => {
    const codeB = encodeCode128('Code 128');
    expect(codeB.codeValues[0]).toBe(CODE128_START_B);
    expect(codeB.checkDigit).toBe(64);
    expect(codeB.codeValues[codeB.codeValues.length - 1]).toBe(CODE128_STOP);
    expect(decodeCode128Binary(codeB.binary)).toBe('Code 128');

    const codeC = encodeCode128('123456');
    expect(codeC.codeValues).toEqual([
      CODE128_START_C,
      12,
      34,
      56,
      44,
      CODE128_STOP,
    ]);
    expect(codeC.checkDigit).toBe(44);
    expect(decodeCode128Binary(codeC.binary)).toBe('123456');
  });

  it('auto-switches between Code B and Code C for real invoice numbers with 14-digit timestamps', () => {
    const invoiceNo = 'INV-20261224140725-3755B9CE2F66';
    const encoded = encodeCode128(invoiceNo);

    // Start B -> "INV-" -> Code C -> 7 pairs ("20261224140725") -> Code B -> "-" -> Code C -> 2 pairs ("3755") -> Code B -> "B9CE2F66" -> check -> Stop
    expect(encoded.codeValues.slice(0, 15)).toEqual([
      CODE128_START_B,
      41, // I
      46, // N
      54, // V
      13, // -
      CODE128_CODE_C,
      20,
      26,
      12,
      24,
      14,
      7,
      25,
      CODE128_CODE_B,
      13, // -
    ]);
    expect(encoded.codeValues).toContain(CODE128_CODE_C);
    expect(encoded.codeValues).toContain(CODE128_CODE_B);

    // 28 11-module symbols + 13-module Stop = 321 symbol modules + 20 quiet-zone modules = 341 total
    // (55 modules narrower than pure Code B's 396 modules)
    expect(encoded.codeValues).toHaveLength(29);
    expect(encoded.symbolModules).toBe(28 * 11 + 13);
    expect(encoded.totalModules).toBe(341);
    expect(encoded.binary).toHaveLength(341);
    expect(decodeCode128Binary(encoded.binary)).toBe(invoiceNo);
  });

  it('switches to Code C for trailing 4-digit invoice and return suffixes', () => {
    const branchInvoice = 'INV-MED-DT-0005';
    const encodedInvoice = encodeCode128(branchInvoice);
    expect(encodedInvoice.codeValues.slice(0, -2)).toEqual([
      CODE128_START_B,
      41, // I
      46, // N
      54, // V
      13, // -
      45, // M
      37, // E
      36, // D
      13, // -
      36, // D
      52, // T
      13, // -
      CODE128_CODE_C,
      0, // 00
      5, // 05
    ]);
    expect(encodedInvoice.symbolModules).toBe(16 * 11 + 13);
    expect(encodedInvoice.totalModules).toBe(16 * 11 + 13 + 20);
    expect(decodeCode128Binary(encodedInvoice.binary)).toBe(branchInvoice);

    const returnNo = 'RET-20261224-0009';
    const encodedReturn = encodeCode128(returnNo);
    expect(encodedReturn.codeValues.slice(0, -2)).toEqual([
      CODE128_START_B,
      50, // R
      37, // E
      52, // T
      13, // -
      CODE128_CODE_C,
      20,
      26,
      12,
      24,
      CODE128_CODE_B,
      13, // -
      CODE128_CODE_C,
      0,
      9,
    ]);
    expect(decodeCode128Binary(encodedReturn.binary)).toBe(returnNo);
  });

  it('handles odd digit runs, 2-digit strings, leading digit runs, and full printable ASCII', () => {
    const samples = [
      '00',
      '123',
      '1234',
      '12345',
      '12345-ABC',
      'INV-00005',
      'RET-MED-DT-0001',
      'RET-20261224140725-99999',
      'A',
      ' ~!@#$%^&*()_+-=[]{}|;:,.<>?/',
    ];

    for (const sample of samples) {
      const encoded = encodeCode128(sample);
      expect(encoded.quietZone).toBe(CODE128_QUIET_ZONE_MODULES);
      expect(encoded.totalModules).toBe(
        encoded.symbolModules + CODE128_QUIET_ZONE_MODULES * 2
      );
      expect(encoded.binary).toHaveLength(encoded.totalModules);
      expect(decodeCode128Binary(encoded.binary)).toBe(sample);
    }

    // Odd 5-digit trailing run emits 1 digit in Code B then switches to Code C for last 4 digits
    const oddTrailing = encodeCode128('INV-00005');
    expect(oddTrailing.codeValues.slice(0, -2)).toEqual([
      CODE128_START_B,
      41, // I
      46, // N
      54, // V
      13, // -
      16, // '0' in Code B
      CODE128_CODE_C,
      0, // 00
      5, // 05
    ]);
  });

  it('matches bar coordinates, quiet zones, and bar-width sums exactly to the binary stream', () => {
    const encoded = encodeCode128('INV-20261224140725-3755B9CE2F66');

    // First bar starts immediately after the 10-module left quiet zone
    expect(encoded.bars[0]?.x).toBe(CODE128_QUIET_ZONE_MODULES);

    // Last bar ends immediately before the 10-module right quiet zone
    const lastBar = encoded.bars[encoded.bars.length - 1];
    expect(lastBar).toBeDefined();
    expect((lastBar?.x ?? 0) + (lastBar?.width ?? 0)).toBe(
      encoded.totalModules - CODE128_QUIET_ZONE_MODULES
    );

    // Total black-module count equals exact sum of bar widths
    const onesCount = [...encoded.binary].filter((bit) => bit === '1').length;
    const barWidthSum = encoded.bars.reduce((sum, bar) => sum + bar.width, 0);
    expect(barWidthSum).toBe(onesCount);

    // Reconstruct binary strictly from bars[] and compare 1:1
    const rebuilt = Array<string>(encoded.totalModules).fill('0');
    for (const bar of encoded.bars) {
      for (let x = bar.x; x < bar.x + bar.width; x += 1) {
        rebuilt[x] = '1';
      }
    }
    expect(rebuilt.join('')).toBe(encoded.binary);

    // SVG path contains one closed subpath per bar with exact height
    const path = code128ToSvgPath(encoded, 46);
    expect(path.match(/Z/g)).toHaveLength(encoded.bars.length);
    expect(path.startsWith(`M${CODE128_QUIET_ZONE_MODULES} 0h`)).toBe(true);
    expect(path).toContain('v46h-');
  });

  it('rejects empty strings, non-ASCII characters, and invalid SVG heights', () => {
    expect(() => encodeCode128('')).toThrow(RangeError);
    expect(() => encodeCode128('INV\n001')).toThrow(RangeError);
    expect(() => encodeCode128('فاتورة-1')).toThrow(RangeError);

    const encoded = encodeCode128('INV-0001');
    expect(() => code128ToSvgPath(encoded, 0)).toThrow(RangeError);
    expect(() => code128ToSvgPath(encoded, -10)).toThrow(RangeError);
  });
});
