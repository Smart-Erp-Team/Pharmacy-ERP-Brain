import { describe, expect, it } from 'vitest';
import {
  computeDataMatrixEcc,
  dataMatrixToSvgPath,
  encodeDataMatrixAscii,
  generateDataMatrix,
  type DataMatrixMatrix,
} from './dataMatrix';

const GF_EXP = new Uint8Array(512);
const GF_LOG = new Uint8Array(256);

(() => {
  let value = 1;
  for (let i = 0; i < 255; i += 1) {
    GF_EXP[i] = value;
    GF_LOG[value] = i;
    value <<= 1;
    if (value & 0x100) value ^= 0x12d;
  }
  for (let i = 255; i < 512; i += 1) {
    GF_EXP[i] = GF_EXP[i - 255] ?? 0;
  }
})();

function gfMul(a: number, b: number): number {
  if (a === 0 || b === 0) return 0;
  return GF_EXP[(GF_LOG[a] ?? 0) + (GF_LOG[b] ?? 0)] ?? 0;
}

function evalPoly(poly: readonly number[], x: number): number {
  let acc = 0;
  for (const coeff of poly) {
    acc = gfMul(acc, x) ^ coeff;
  }
  return acc;
}

function extractMappingMatrix(dm: DataMatrixMatrix): boolean[][] {
  const blockStride = dm.size / dm.regionsPerSide;
  const regionDataSize = blockStride - 2;
  const side = regionDataSize * dm.regionsPerSide;
  const mapping: boolean[][] = Array.from({ length: side }, () =>
    Array<boolean>(side).fill(false)
  );
  for (let rr = 0; rr < dm.regionsPerSide; rr += 1) {
    for (let rc = 0; rc < dm.regionsPerSide; rc += 1) {
      const top = rr * blockStride;
      const left = rc * blockStride;
      for (let dr = 0; dr < regionDataSize; dr += 1) {
        const destRow = mapping[rr * regionDataSize + dr];
        const srcRow = dm.modules[top + 1 + dr];
        if (!destRow || !srcRow) continue;
        for (let dc = 0; dc < regionDataSize; dc += 1) {
          destRow[rc * regionDataSize + dc] = srcRow[left + 1 + dc] ?? false;
        }
      }
    }
  }
  return mapping;
}

function unplaceCodewords(mapping: readonly (readonly boolean[])[]): number[] {
  const nrow = mapping.length;
  const ncol = mapping[0]?.length ?? 0;
  const visited: boolean[] = Array<boolean>(nrow * ncol).fill(false);
  const codewords: number[] = [];

  const readBit = (row: number, col: number, bit: number): number => {
    let r = row;
    let c = col;
    if (r < 0) {
      r += nrow;
      c += 4 - ((nrow + 4) % 8);
    }
    if (c < 0) {
      c += ncol;
      r += 4 - ((ncol + 4) % 8);
    }
    visited[r * ncol + c] = true;
    return mapping[r]?.[c] ? 1 << (8 - bit) : 0;
  };

  const readUtah = (row: number, col: number): number =>
    readBit(row - 2, col - 2, 1) |
    readBit(row - 2, col - 1, 2) |
    readBit(row - 1, col - 2, 3) |
    readBit(row - 1, col - 1, 4) |
    readBit(row - 1, col, 5) |
    readBit(row, col - 2, 6) |
    readBit(row, col - 1, 7) |
    readBit(row, col, 8);

  const readCorner1 = (): number =>
    readBit(nrow - 1, 0, 1) |
    readBit(nrow - 1, 1, 2) |
    readBit(nrow - 1, 2, 3) |
    readBit(0, ncol - 2, 4) |
    readBit(0, ncol - 1, 5) |
    readBit(1, ncol - 1, 6) |
    readBit(2, ncol - 1, 7) |
    readBit(3, ncol - 1, 8);

  const readCorner2 = (): number =>
    readBit(nrow - 3, 0, 1) |
    readBit(nrow - 2, 0, 2) |
    readBit(nrow - 1, 0, 3) |
    readBit(0, ncol - 4, 4) |
    readBit(0, ncol - 3, 5) |
    readBit(0, ncol - 2, 6) |
    readBit(0, ncol - 1, 7) |
    readBit(1, ncol - 1, 8);

  const readCorner3 = (): number =>
    readBit(nrow - 3, 0, 1) |
    readBit(nrow - 2, 0, 2) |
    readBit(nrow - 1, 0, 3) |
    readBit(0, ncol - 2, 4) |
    readBit(0, ncol - 1, 5) |
    readBit(1, ncol - 1, 6) |
    readBit(2, ncol - 1, 7) |
    readBit(3, ncol - 1, 8);

  const readCorner4 = (): number =>
    readBit(nrow - 1, 0, 1) |
    readBit(nrow - 1, ncol - 1, 2) |
    readBit(0, ncol - 3, 3) |
    readBit(0, ncol - 2, 4) |
    readBit(0, ncol - 1, 5) |
    readBit(1, ncol - 3, 6) |
    readBit(1, ncol - 2, 7) |
    readBit(1, ncol - 1, 8);

  let row = 4;
  let col = 0;

  do {
    if (row === nrow && col === 0) codewords.push(readCorner1());
    if (row === nrow - 2 && col === 0 && ncol % 4 !== 0) {
      codewords.push(readCorner2());
    }
    if (row === nrow - 2 && col === 0 && ncol % 8 === 4) {
      codewords.push(readCorner3());
    }
    if (row === nrow + 4 && col === 2 && ncol % 8 === 0) {
      codewords.push(readCorner4());
    }

    do {
      if (row < nrow && col >= 0 && !visited[row * ncol + col]) {
        codewords.push(readUtah(row, col));
      }
      row -= 2;
      col += 2;
    } while (row >= 0 && col < ncol);
    row += 1;
    col += 3;

    do {
      if (row >= 0 && col < ncol && !visited[row * ncol + col]) {
        codewords.push(readUtah(row, col));
      }
      row += 2;
      col -= 2;
    } while (row < nrow && col >= 0);
    row += 3;
    col += 1;
  } while (row < nrow || col < ncol);

  return codewords;
}

function decodeAsciiCodewords(codewords: readonly number[]): string {
  const bytes: number[] = [];
  for (let i = 0; i < codewords.length; i += 1) {
    const cw = codewords[i] ?? 0;
    if (cw === 129) break; // pad codeword terminates data stream
    if (cw >= 1 && cw <= 128) {
      bytes.push(cw - 1);
    } else if (cw >= 130 && cw <= 229) {
      const pair = cw - 130;
      bytes.push(0x30 + Math.floor(pair / 10), 0x30 + (pair % 10));
    } else if (cw === 235) {
      const shifted = codewords[++i] ?? 0;
      bytes.push(shifted + 127);
    } else {
      throw new Error(`Unexpected codeword in ASCII test stream: ${cw}`);
    }
  }
  return new TextDecoder().decode(new Uint8Array(bytes));
}

function assertFinderAndTimingPatterns(dm: DataMatrixMatrix): void {
  const blockStride = dm.size / dm.regionsPerSide;
  for (let rr = 0; rr < dm.regionsPerSide; rr += 1) {
    for (let rc = 0; rc < dm.regionsPerSide; rc += 1) {
      const top = rr * blockStride;
      const left = rc * blockStride;
      const bottom = top + blockStride - 1;
      const right = left + blockStride - 1;

      for (let dc = 0; dc < blockStride; dc += 1) {
        expect(dm.modules[top]?.[left + dc]).toBe(dc % 2 === 0);
        expect(dm.modules[bottom]?.[left + dc]).toBe(true);
      }
      for (let dr = 0; dr < blockStride; dr += 1) {
        expect(dm.modules[top + dr]?.[left]).toBe(true);
        expect(dm.modules[top + dr]?.[right]).toBe(dr % 2 === 1);
      }
    }
  }
}

function decodeAndVerify(text: string): DataMatrixMatrix {
  const dm = generateDataMatrix(text);
  assertFinderAndTimingPatterns(dm);

  const mapping = extractMappingMatrix(dm);
  const stream = unplaceCodewords(mapping);
  expect(stream).toHaveLength(dm.dataCodewords + dm.ecCodewords);

  // Every ECC 200 Reed-Solomon syndrome at roots α^1 .. α^ecCodewords must equal 0.
  for (let rootExp = 1; rootExp <= dm.ecCodewords; rootExp += 1) {
    expect(evalPoly(stream, GF_EXP[rootExp] ?? 1)).toBe(0);
  }

  const dataOnly = stream.slice(0, dm.dataCodewords);
  // Raw payloads must never prepend GS1 FNC1 (232).
  expect(dataOnly[0]).not.toBe(232);
  expect(decodeAsciiCodewords(dataOnly)).toBe(text);
  return dm;
}

describe('Pure-TS ISO/IEC 16022 DataMatrix ECC 200 Generator', () => {
  it('matches the ISO/IEC 16022 Annex E "123456" reference vector exactly', () => {
    const data = encodeDataMatrixAscii(new TextEncoder().encode('123456'));
    expect(data).toEqual([142, 164, 186]);

    const ecc = computeDataMatrixEcc(new Uint8Array(data), 5);
    expect(Array.from(ecc)).toEqual([114, 25, 5, 88, 102]);
  });

  it('applies ISO/IEC 16022 253-state randomized padding after codeword 129', () => {
    const dm = generateDataMatrix('A');
    expect(dm.size).toBe(10);
    const stream = unplaceCodewords(extractMappingMatrix(dm));
    expect(stream.slice(0, 3)).toEqual([66, 129, 70]);
    for (let rootExp = 1; rootExp <= dm.ecCodewords; rootExp += 1) {
      expect(evalPoly(stream, GF_EXP[rootExp] ?? 1)).toBe(0);
    }
  });

  it('round-trips exact invoice and return numbers with no GS1 (01) prefix', () => {
    const invLong = decodeAndVerify('INV-20261224140725-3755B9CE2F66');
    expect(invLong.size).toBe(20);
    expect(invLong.quietZone).toBe(2);

    const invShort = decodeAndVerify('INV-0001');
    expect(invShort.size).toBe(14);

    const ret = decodeAndVerify('RET-20261224-0009');
    expect(ret.size).toBe(16);
  });

  it('round-trips across every square ECC 200 size from 10×10 to 44×44', () => {
    const payloads: readonly [string, number][] = [
      ['123456', 10],
      ['A', 10],
      ['AB12', 10],
      ['ABC1234', 12],
      ['INV-12345678', 14],
      ['INV-123456789', 16],
      ['A'.repeat(18), 18],
      ['A'.repeat(22), 20],
      ['A'.repeat(30), 22],
      ['A'.repeat(36), 24],
      ['A'.repeat(44), 26],
      ['A'.repeat(62), 32],
      ['A'.repeat(86), 36],
      ['A'.repeat(114), 40],
      ['A'.repeat(144), 44],
      ['RET-2026/01_99', 16],
      ['Café-42', 16],
    ];

    for (const [text, expectedSize] of payloads) {
      const dm = decodeAndVerify(text);
      expect(dm.size).toBe(expectedSize);
    }
  });

  it('throws RangeError when encoded payload exceeds 44×44 square capacity', () => {
    expect(() => generateDataMatrix('A'.repeat(145))).toThrow(RangeError);
  });

  it('serializes compact SVG path offset by the 2-module quiet zone', () => {
    const dm = generateDataMatrix('RET-20261224-0009');
    const path = dataMatrixToSvgPath(dm);
    const q = dm.quietZone;
    // Top-left module (0,0) is dark and shifted by quiet zone (2,2).
    expect(path.startsWith(`M${q} ${q}h1v1h-1z`)).toBe(true);
    // Solid bottom finder spans all `dm.size` columns as one merged run.
    expect(path).toContain(
      `M${q} ${dm.size - 1 + q}h${dm.size}v1h-${dm.size}z`
    );
    expect(path).not.toContain('M0 ');
  });
});
