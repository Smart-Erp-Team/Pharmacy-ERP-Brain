import { describe, expect, it } from 'vitest';
import { generateQrCodeMatrix, qrMatrixToSvgPath } from './qrCode';

function assertFinderPattern(
  modules: readonly (readonly boolean[])[],
  topRow: number,
  leftCol: number
) {
  for (let r = 0; r < 7; r += 1) {
    for (let c = 0; c < 7; c += 1) {
      const expected =
        r === 0 ||
        r === 6 ||
        c === 0 ||
        c === 6 ||
        (r >= 2 && r <= 4 && c >= 2 && c <= 4);
      expect(modules[topRow + r]?.[leftCol + c]).toBe(expected);
    }
  }
}

function readFormatBitsTopLeft(
  modules: readonly (readonly boolean[])[]
): number {
  const coords: readonly [number, number][] = [
    [8, 0],
    [8, 1],
    [8, 2],
    [8, 3],
    [8, 4],
    [8, 5],
    [8, 7],
    [8, 8],
    [7, 8],
    [5, 8],
    [4, 8],
    [3, 8],
    [2, 8],
    [1, 8],
    [0, 8],
  ];
  let bits = 0;
  for (const [r, c] of coords) {
    bits = (bits << 1) | (modules[r]?.[c] ? 1 : 0);
  }
  return bits;
}

function readFormatBitsSplit(modules: readonly (readonly boolean[])[]): number {
  const size = modules.length;
  const coords: readonly [number, number][] = [
    [size - 1, 8],
    [size - 2, 8],
    [size - 3, 8],
    [size - 4, 8],
    [size - 5, 8],
    [size - 6, 8],
    [size - 7, 8],
    [8, size - 8],
    [8, size - 7],
    [8, size - 6],
    [8, size - 5],
    [8, size - 4],
    [8, size - 3],
    [8, size - 2],
    [8, size - 1],
  ];
  let bits = 0;
  for (const [r, c] of coords) {
    bits = (bits << 1) | (modules[r]?.[c] ? 1 : 0);
  }
  return bits;
}

describe('Pure-TS ISO/IEC 18004 QR Code Generator (Level M, Byte Mode)', () => {
  it('auto-selects Versions 1 through 6 and rejects payloads above 106 bytes', () => {
    expect(generateQrCodeMatrix('INV-0001')).toMatchObject({
      version: 1,
      size: 21,
      quietZone: 4,
    });
    expect(generateQrCodeMatrix('INV-20261224-00001234')).toMatchObject({
      version: 2,
      size: 25,
    });
    expect(
      generateQrCodeMatrix('INV-20261224140725-3755B9CE2F66')
    ).toMatchObject({
      version: 3,
      size: 29,
    });
    expect(generateQrCodeMatrix('A'.repeat(50))).toMatchObject({
      version: 4,
      size: 33,
    });
    expect(generateQrCodeMatrix('A'.repeat(75))).toMatchObject({
      version: 5,
      size: 37,
    });
    expect(generateQrCodeMatrix('A'.repeat(106))).toMatchObject({
      version: 6,
      size: 41,
    });
    expect(() => generateQrCodeMatrix('A'.repeat(107))).toThrow(RangeError);
  });

  it('produces valid finder, timing, dark module, alignment, and mirrored Level-M format patterns', () => {
    const qr = generateQrCodeMatrix('INV-20261224140725-3755B9CE2F66');
    const { size, modules } = qr;

    expect(modules).toHaveLength(size);
    for (const row of modules) {
      expect(row).toHaveLength(size);
    }

    assertFinderPattern(modules, 0, 0);
    assertFinderPattern(modules, 0, size - 7);
    assertFinderPattern(modules, size - 7, 0);

    for (let i = 8; i < size - 8; i += 1) {
      expect(modules[6]?.[i]).toBe(i % 2 === 0);
      expect(modules[i]?.[6]).toBe(i % 2 === 0);
    }

    expect(modules[size - 8]?.[8]).toBe(true);

    expect(modules[22]?.[22]).toBe(true);
    expect(modules[21]?.[22]).toBe(false);
    expect(modules[20]?.[22]).toBe(true);

    const fmtTopLeft = readFormatBitsTopLeft(modules);
    const fmtSplit = readFormatBitsSplit(modules);
    expect(fmtTopLeft).toBe(fmtSplit);
    const unmasked = fmtTopLeft ^ 0x5412;
    const ecLevelBits = (unmasked >>> 13) & 0b11;
    expect(ecLevelBits).toBe(0b00);
  });

  it('serializes compact SVG path offset by the 4-module quiet zone', () => {
    const qr = generateQrCodeMatrix('RET-20261224-0001');
    const path = qrMatrixToSvgPath(qr);
    expect(path.startsWith('M4 4h7v1h-7z')).toBe(true);
    expect(path).not.toContain('M0 ');
  });
});
