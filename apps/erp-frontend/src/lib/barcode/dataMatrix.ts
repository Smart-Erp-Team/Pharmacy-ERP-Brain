/**
 * Zero-dependency ISO/IEC 16022 DataMatrix ECC 200 square symbol generator
 * (ASCII/byte encodation + GF(256)/0x12D Reed-Solomon error correction)
 * for crisp SVG thermal receipt rendering.
 */

export interface DataMatrixMatrix {
  readonly size: number;
  readonly quietZone: number;
  readonly dataCodewords: number;
  readonly ecCodewords: number;
  readonly regionsPerSide: number;
  readonly modules: readonly (readonly boolean[])[];
}

interface DataMatrixSpec {
  readonly size: number;
  readonly regionDataSize: number;
  readonly regionsPerSide: number;
  readonly dataCodewords: number;
  readonly ecCodewords: number;
}

// ISO/IEC 16022 Table 7 — Square ECC 200 symbols (10×10 through 44×44, 1 RS block each)
const SQUARE_SPECS: readonly DataMatrixSpec[] = [
  {
    size: 10,
    regionDataSize: 8,
    regionsPerSide: 1,
    dataCodewords: 3,
    ecCodewords: 5,
  },
  {
    size: 12,
    regionDataSize: 10,
    regionsPerSide: 1,
    dataCodewords: 5,
    ecCodewords: 7,
  },
  {
    size: 14,
    regionDataSize: 12,
    regionsPerSide: 1,
    dataCodewords: 8,
    ecCodewords: 10,
  },
  {
    size: 16,
    regionDataSize: 14,
    regionsPerSide: 1,
    dataCodewords: 12,
    ecCodewords: 12,
  },
  {
    size: 18,
    regionDataSize: 16,
    regionsPerSide: 1,
    dataCodewords: 18,
    ecCodewords: 14,
  },
  {
    size: 20,
    regionDataSize: 18,
    regionsPerSide: 1,
    dataCodewords: 22,
    ecCodewords: 18,
  },
  {
    size: 22,
    regionDataSize: 20,
    regionsPerSide: 1,
    dataCodewords: 30,
    ecCodewords: 20,
  },
  {
    size: 24,
    regionDataSize: 22,
    regionsPerSide: 1,
    dataCodewords: 36,
    ecCodewords: 24,
  },
  {
    size: 26,
    regionDataSize: 24,
    regionsPerSide: 1,
    dataCodewords: 44,
    ecCodewords: 28,
  },
  {
    size: 32,
    regionDataSize: 14,
    regionsPerSide: 2,
    dataCodewords: 62,
    ecCodewords: 36,
  },
  {
    size: 36,
    regionDataSize: 16,
    regionsPerSide: 2,
    dataCodewords: 86,
    ecCodewords: 42,
  },
  {
    size: 40,
    regionDataSize: 18,
    regionsPerSide: 2,
    dataCodewords: 114,
    ecCodewords: 48,
  },
  {
    size: 44,
    regionDataSize: 20,
    regionsPerSide: 2,
    dataCodewords: 144,
    ecCodewords: 56,
  },
];

// 2-module quiet zone exceeds ISO/IEC 16022's 1-module minimum for reliable thermal scans.
const QUIET_ZONE_MODULES = 2;
const GF_POLY = 0x12d; // x^8 + x^5 + x^3 + x^2 + 1 (301)

const GF_EXP = new Uint8Array(512);
const GF_LOG = new Uint8Array(256);

(() => {
  let value = 1;
  for (let i = 0; i < 255; i += 1) {
    GF_EXP[i] = value;
    GF_LOG[value] = i;
    value <<= 1;
    if (value & 0x100) {
      value ^= GF_POLY;
    }
  }
  for (let i = 255; i < 512; i += 1) {
    GF_EXP[i] = GF_EXP[i - 255] ?? 0;
  }
})();

function gfMultiply(a: number, b: number): number {
  if (a === 0 || b === 0) return 0;
  return GF_EXP[(GF_LOG[a] ?? 0) + (GF_LOG[b] ?? 0)] ?? 0;
}

/**
 * Builds the ECC 200 Reed-Solomon generator polynomial with roots α^1 .. α^ecCount
 * over GF(256) modulo 0x12d (coefficients stored descending: [x^k, ..., x^0]).
 */
function buildRsGenerator(ecCount: number): Uint8Array {
  let poly = new Uint8Array([1]);
  for (let i = 1; i <= ecCount; i += 1) {
    const next = new Uint8Array(poly.length + 1);
    const root = GF_EXP[i] ?? 1;
    for (let j = 0; j < poly.length; j += 1) {
      const coeff = poly[j] ?? 0;
      next[j] = (next[j] ?? 0) ^ coeff;
      next[j + 1] = (next[j + 1] ?? 0) ^ gfMultiply(coeff, root);
    }
    poly = next;
  }
  return poly;
}

/**
 * Computes ECC 200 Reed-Solomon checkwords for a single data block.
 */
export function computeDataMatrixEcc(
  data: Uint8Array,
  ecCount: number
): Uint8Array {
  const generator = buildRsGenerator(ecCount);
  const remainder = new Uint8Array(ecCount);
  for (let i = 0; i < data.length; i += 1) {
    const factor = (data[i] ?? 0) ^ (remainder[0] ?? 0);
    for (let j = 0; j < ecCount - 1; j += 1) {
      remainder[j] = remainder[j + 1] ?? 0;
    }
    remainder[ecCount - 1] = 0;
    if (factor !== 0) {
      for (let j = 0; j < ecCount; j += 1) {
        remainder[j] =
          (remainder[j] ?? 0) ^ gfMultiply(generator[j + 1] ?? 0, factor);
      }
    }
  }
  return remainder;
}

function isDigitByte(byte: number): boolean {
  return byte >= 0x30 && byte <= 0x39;
}

/**
 * Encodes raw bytes using ISO/IEC 16022 ASCII encodation (digit pairs compressed
 * to value + 130, ASCII 0–127 as value + 1, extended 128–255 via Upper Shift 235).
 */
export function encodeDataMatrixAscii(bytes: Uint8Array): number[] {
  const codewords: number[] = [];
  let i = 0;
  while (i < bytes.length) {
    const current = bytes[i] ?? 0;
    const next = bytes[i + 1];
    if (next !== undefined && isDigitByte(current) && isDigitByte(next)) {
      codewords.push((current - 0x30) * 10 + (next - 0x30) + 130);
      i += 2;
    } else if (current >= 128) {
      codewords.push(235, current - 127);
      i += 1;
    } else {
      codewords.push(current + 1);
      i += 1;
    }
  }
  return codewords;
}

function randomize253State(codewordPosition1Based: number): number {
  const pseudoRandom = ((149 * codewordPosition1Based) % 253) + 1;
  const temp = 129 + pseudoRandom;
  return temp <= 254 ? temp : temp - 254;
}

function padDataCodewords(
  encoded: readonly number[],
  capacity: number
): Uint8Array {
  const padded = new Uint8Array(capacity);
  for (let i = 0; i < encoded.length; i += 1) {
    padded[i] = encoded[i] ?? 0;
  }
  if (encoded.length < capacity) {
    padded[encoded.length] = 129;
  }
  for (let i = encoded.length + 1; i < capacity; i += 1) {
    padded[i] = randomize253State(i + 1);
  }
  return padded;
}

function selectSquareSpec(codewordCount: number): DataMatrixSpec {
  for (const spec of SQUARE_SPECS) {
    if (codewordCount <= spec.dataCodewords) {
      return spec;
    }
  }
  throw new RangeError(
    `DataMatrix payload (${codewordCount} codewords) exceeds maximum 44×44 square capacity (144 codewords).`
  );
}

/**
 * Places codewords into the mapping matrix using the ISO/IEC 16022 Annex F
 * Utah diagonal placement algorithm.
 */
function placeCodewords(
  codewords: Uint8Array,
  nrow: number,
  ncol: number
): boolean[][] {
  const grid: boolean[][] = Array.from({ length: nrow }, () =>
    Array<boolean>(ncol).fill(false)
  );
  const placed: boolean[] = Array<boolean>(nrow * ncol).fill(false);

  const setBit = (row: number, col: number, chr: number, bit: number): void => {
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
    const targetRow = grid[r];
    if (targetRow) {
      targetRow[c] = ((chr >>> (8 - bit)) & 1) === 1;
      placed[r * ncol + c] = true;
    }
  };

  const utah = (row: number, col: number, chr: number): void => {
    setBit(row - 2, col - 2, chr, 1);
    setBit(row - 2, col - 1, chr, 2);
    setBit(row - 1, col - 2, chr, 3);
    setBit(row - 1, col - 1, chr, 4);
    setBit(row - 1, col, chr, 5);
    setBit(row, col - 2, chr, 6);
    setBit(row, col - 1, chr, 7);
    setBit(row, col, chr, 8);
  };

  const corner1 = (chr: number): void => {
    setBit(nrow - 1, 0, chr, 1);
    setBit(nrow - 1, 1, chr, 2);
    setBit(nrow - 1, 2, chr, 3);
    setBit(0, ncol - 2, chr, 4);
    setBit(0, ncol - 1, chr, 5);
    setBit(1, ncol - 1, chr, 6);
    setBit(2, ncol - 1, chr, 7);
    setBit(3, ncol - 1, chr, 8);
  };

  const corner2 = (chr: number): void => {
    setBit(nrow - 3, 0, chr, 1);
    setBit(nrow - 2, 0, chr, 2);
    setBit(nrow - 1, 0, chr, 3);
    setBit(0, ncol - 4, chr, 4);
    setBit(0, ncol - 3, chr, 5);
    setBit(0, ncol - 2, chr, 6);
    setBit(0, ncol - 1, chr, 7);
    setBit(1, ncol - 1, chr, 8);
  };

  const corner3 = (chr: number): void => {
    setBit(nrow - 3, 0, chr, 1);
    setBit(nrow - 2, 0, chr, 2);
    setBit(nrow - 1, 0, chr, 3);
    setBit(0, ncol - 2, chr, 4);
    setBit(0, ncol - 1, chr, 5);
    setBit(1, ncol - 1, chr, 6);
    setBit(2, ncol - 1, chr, 7);
    setBit(3, ncol - 1, chr, 8);
  };

  const corner4 = (chr: number): void => {
    setBit(nrow - 1, 0, chr, 1);
    setBit(nrow - 1, ncol - 1, chr, 2);
    setBit(0, ncol - 3, chr, 3);
    setBit(0, ncol - 2, chr, 4);
    setBit(0, ncol - 1, chr, 5);
    setBit(1, ncol - 3, chr, 6);
    setBit(1, ncol - 2, chr, 7);
    setBit(1, ncol - 1, chr, 8);
  };

  let row = 4;
  let col = 0;
  let idx = 0;

  do {
    if (row === nrow && col === 0) {
      corner1(codewords[idx++] ?? 0);
    }
    if (row === nrow - 2 && col === 0 && ncol % 4 !== 0) {
      corner2(codewords[idx++] ?? 0);
    }
    if (row === nrow - 2 && col === 0 && ncol % 8 === 4) {
      corner3(codewords[idx++] ?? 0);
    }
    if (row === nrow + 4 && col === 2 && ncol % 8 === 0) {
      corner4(codewords[idx++] ?? 0);
    }

    do {
      if (row < nrow && col >= 0 && !placed[row * ncol + col]) {
        utah(row, col, codewords[idx++] ?? 0);
      }
      row -= 2;
      col += 2;
    } while (row >= 0 && col < ncol);
    row += 1;
    col += 3;

    do {
      if (row >= 0 && col < ncol && !placed[row * ncol + col]) {
        utah(row, col, codewords[idx++] ?? 0);
      }
      row += 2;
      col -= 2;
    } while (row < nrow && col >= 0);
    row += 3;
    col += 1;
  } while (row < nrow || col < ncol);

  // ISO/IEC 16022 fixed pattern for unfilled lower-right corner in certain sizes.
  if (!placed[(nrow - 1) * ncol + (ncol - 1)]) {
    const lastRow = grid[nrow - 1];
    const prevRow = grid[nrow - 2];
    if (lastRow) lastRow[ncol - 1] = true;
    if (prevRow) prevRow[ncol - 2] = true;
  }

  return grid;
}

function addFinderAndAlignmentPatterns(
  mapping: readonly (readonly boolean[])[],
  spec: DataMatrixSpec
): boolean[][] {
  const { size, regionDataSize, regionsPerSide } = spec;
  const full: boolean[][] = Array.from({ length: size }, () =>
    Array<boolean>(size).fill(false)
  );
  const blockStride = regionDataSize + 2;

  for (let rr = 0; rr < regionsPerSide; rr += 1) {
    for (let rc = 0; rc < regionsPerSide; rc += 1) {
      const top = rr * blockStride;
      const left = rc * blockStride;
      const bottom = top + regionDataSize + 1;
      const right = left + regionDataSize + 1;

      for (let dc = 0; dc < blockStride; dc += 1) {
        const topRow = full[top];
        const bottomRow = full[bottom];
        if (topRow) topRow[left + dc] = dc % 2 === 0;
        if (bottomRow) bottomRow[left + dc] = true;
      }

      for (let dr = 0; dr < blockStride; dr += 1) {
        const r = full[top + dr];
        if (r) {
          r[left] = true;
          r[right] = dr % 2 === 1;
        }
      }

      for (let dr = 0; dr < regionDataSize; dr += 1) {
        const targetRow = full[top + 1 + dr];
        const sourceRow = mapping[rr * regionDataSize + dr];
        if (!targetRow || !sourceRow) continue;
        for (let dc = 0; dc < regionDataSize; dc += 1) {
          targetRow[left + 1 + dc] =
            sourceRow[rc * regionDataSize + dc] ?? false;
        }
      }
    }
  }

  return full;
}

/**
 * Generates a square ISO/IEC 16022 DataMatrix ECC 200 matrix for raw text
 * (no GS1 AI prefixes added) with a 2-module quiet zone.
 */
export function generateDataMatrix(text: string): DataMatrixMatrix {
  const bytes = new TextEncoder().encode(text);
  const encoded = encodeDataMatrixAscii(bytes);
  const spec = selectSquareSpec(encoded.length);
  const data = padDataCodewords(encoded, spec.dataCodewords);
  const ecc = computeDataMatrixEcc(data, spec.ecCodewords);

  const stream = new Uint8Array(data.length + ecc.length);
  stream.set(data, 0);
  stream.set(ecc, data.length);

  const mappingSide = spec.regionDataSize * spec.regionsPerSide;
  const mapping = placeCodewords(stream, mappingSide, mappingSide);
  const modules = addFinderAndAlignmentPatterns(mapping, spec);

  return {
    size: spec.size,
    quietZone: QUIET_ZONE_MODULES,
    dataCodewords: spec.dataCodewords,
    ecCodewords: spec.ecCodewords,
    regionsPerSide: spec.regionsPerSide,
    modules,
  };
}

/**
 * Converts a DataMatrix matrix into a single compact SVG path string with
 * horizontal run-length merging offset by the quiet zone.
 */
export function dataMatrixToSvgPath(matrix: DataMatrixMatrix): string {
  const q = matrix.quietZone;
  const parts: string[] = [];
  for (let r = 0; r < matrix.size; r += 1) {
    const row = matrix.modules[r];
    if (!row) continue;
    let c = 0;
    while (c < matrix.size) {
      if (!row[c]) {
        c += 1;
        continue;
      }
      const start = c;
      while (c < matrix.size && row[c]) {
        c += 1;
      }
      const runWidth = c - start;
      parts.push(`M${start + q} ${r + q}h${runWidth}v1h-${runWidth}z`);
    }
  }
  return parts.join('');
}
