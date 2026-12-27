/**
 * Zero-dependency ISO/IEC 18004 QR Code generator (Byte mode, Error Correction
 * Level M, auto-sizing Versions 1–6, 4-module quiet zone) for crisp SVG
 * thermal receipt rendering.
 */

export interface QrCodeMatrix {
  readonly version: number;
  readonly size: number;
  readonly quietZone: number;
  readonly modules: readonly (readonly boolean[])[];
}

interface VersionSpec {
  readonly version: number;
  readonly size: number;
  readonly dataCodewords: number;
  readonly ecPerBlock: number;
  readonly blockCount: number;
  readonly alignmentCenters: readonly number[];
}

// ISO/IEC 18004 Table 9 & Annex E — Error Correction Level M (Versions 1–6)
const VERSION_SPECS_M: readonly VersionSpec[] = [
  {
    version: 1,
    size: 21,
    dataCodewords: 16,
    ecPerBlock: 10,
    blockCount: 1,
    alignmentCenters: [],
  },
  {
    version: 2,
    size: 25,
    dataCodewords: 28,
    ecPerBlock: 16,
    blockCount: 1,
    alignmentCenters: [6, 18],
  },
  {
    version: 3,
    size: 29,
    dataCodewords: 44,
    ecPerBlock: 26,
    blockCount: 1,
    alignmentCenters: [6, 22],
  },
  {
    version: 4,
    size: 33,
    dataCodewords: 64,
    ecPerBlock: 18,
    blockCount: 2,
    alignmentCenters: [6, 26],
  },
  {
    version: 5,
    size: 37,
    dataCodewords: 86,
    ecPerBlock: 24,
    blockCount: 2,
    alignmentCenters: [6, 30],
  },
  {
    version: 6,
    size: 41,
    dataCodewords: 108,
    ecPerBlock: 16,
    blockCount: 4,
    alignmentCenters: [6, 34],
  },
];

const QUIET_ZONE_MODULES = 4;
const EC_LEVEL_M_BITS = 0b00;
const FORMAT_MASK = 0x5412;
const FORMAT_GENERATOR = 0x537;

const GF_EXP = new Uint8Array(512);
const GF_LOG = new Uint8Array(256);

(() => {
  let value = 1;
  for (let i = 0; i < 255; i += 1) {
    GF_EXP[i] = value;
    GF_LOG[value] = i;
    value <<= 1;
    if (value & 0x100) {
      value ^= 0x11d;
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

function buildRsGenerator(degree: number): Uint8Array {
  let poly = new Uint8Array([1]);
  for (let i = 0; i < degree; i += 1) {
    const next = new Uint8Array(poly.length + 1);
    const factor = GF_EXP[i] ?? 1;
    for (let j = 0; j < poly.length; j += 1) {
      const coeff = poly[j] ?? 0;
      next[j] = (next[j] ?? 0) ^ coeff;
      next[j + 1] = (next[j + 1] ?? 0) ^ gfMultiply(coeff, factor);
    }
    poly = next;
  }
  return poly;
}

function computeRsRemainder(data: Uint8Array, ecCount: number): Uint8Array {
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

function selectVersion(byteLength: number): VersionSpec {
  const neededBits = 4 + 8 + byteLength * 8;
  for (const spec of VERSION_SPECS_M) {
    if (neededBits <= spec.dataCodewords * 8) {
      return spec;
    }
  }
  throw new RangeError(
    `QR payload length (${byteLength} bytes) exceeds Version 6 Level M capacity (106 bytes).`
  );
}

function encodeDataCodewords(bytes: Uint8Array, spec: VersionSpec): Uint8Array {
  const bits: number[] = [];
  const pushBits = (value: number, length: number) => {
    for (let i = length - 1; i >= 0; i -= 1) {
      bits.push((value >>> i) & 1);
    }
  };

  pushBits(0b0100, 4); // Byte mode
  pushBits(bytes.length, 8); // Character count (Versions 1–9)
  for (const b of bytes) {
    pushBits(b, 8);
  }

  const maxBits = spec.dataCodewords * 8;
  const terminator = Math.min(4, maxBits - bits.length);
  for (let i = 0; i < terminator; i += 1) {
    bits.push(0);
  }
  while (bits.length % 8 !== 0) {
    bits.push(0);
  }

  const out = new Uint8Array(spec.dataCodewords);
  const dataByteCount = bits.length / 8;
  for (let i = 0; i < dataByteCount; i += 1) {
    let byte = 0;
    for (let b = 0; b < 8; b += 1) {
      byte = (byte << 1) | (bits[i * 8 + b] ?? 0);
    }
    out[i] = byte;
  }

  let padIndex = 0;
  for (let i = dataByteCount; i < spec.dataCodewords; i += 1) {
    out[i] = padIndex % 2 === 0 ? 0xec : 0x11;
    padIndex += 1;
  }
  return out;
}

function buildFinalCodewords(bytes: Uint8Array, spec: VersionSpec): Uint8Array {
  const data = encodeDataCodewords(bytes, spec);
  const dataPerBlock = spec.dataCodewords / spec.blockCount;
  const dataBlocks: Uint8Array[] = [];
  const ecBlocks: Uint8Array[] = [];

  for (let b = 0; b < spec.blockCount; b += 1) {
    const start = b * dataPerBlock;
    const block = data.subarray(start, start + dataPerBlock);
    dataBlocks.push(block);
    ecBlocks.push(computeRsRemainder(block, spec.ecPerBlock));
  }

  const totalCodewords = spec.dataCodewords + spec.blockCount * spec.ecPerBlock;
  const result = new Uint8Array(totalCodewords);
  let cursor = 0;

  for (let i = 0; i < dataPerBlock; i += 1) {
    for (const block of dataBlocks) {
      result[cursor++] = block[i] ?? 0;
    }
  }
  for (let i = 0; i < spec.ecPerBlock; i += 1) {
    for (const ec of ecBlocks) {
      result[cursor++] = ec[i] ?? 0;
    }
  }
  return result;
}

function createEmptyGrid(size: number): boolean[][] {
  return Array.from({ length: size }, () => Array<boolean>(size).fill(false));
}

function setFunctionModule(
  modules: boolean[][],
  isFunction: boolean[][],
  row: number,
  col: number,
  dark: boolean
): void {
  const modRow = modules[row];
  const fnRow = isFunction[row];
  if (!modRow || !fnRow) return;
  modRow[col] = dark;
  fnRow[col] = true;
}

function drawFinderPattern(
  modules: boolean[][],
  isFunction: boolean[][],
  topRow: number,
  leftCol: number
): void {
  const size = modules.length;
  for (let dr = -1; dr <= 7; dr += 1) {
    for (let dc = -1; dc <= 7; dc += 1) {
      const r = topRow + dr;
      const c = leftCol + dc;
      if (r < 0 || r >= size || c < 0 || c >= size) continue;
      const isSeparator = dr === -1 || dr === 7 || dc === -1 || dc === 7;
      const isBorder = dr === 0 || dr === 6 || dc === 0 || dc === 6;
      const isCenter = dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4;
      setFunctionModule(
        modules,
        isFunction,
        r,
        c,
        !isSeparator && (isBorder || isCenter)
      );
    }
  }
}

function drawAlignmentPattern(
  modules: boolean[][],
  isFunction: boolean[][],
  centerRow: number,
  centerCol: number
): void {
  for (let dr = -2; dr <= 2; dr += 1) {
    for (let dc = -2; dc <= 2; dc += 1) {
      const dist = Math.max(Math.abs(dr), Math.abs(dc));
      setFunctionModule(
        modules,
        isFunction,
        centerRow + dr,
        centerCol + dc,
        dist !== 1
      );
    }
  }
}

function drawFunctionPatterns(
  modules: boolean[][],
  isFunction: boolean[][],
  spec: VersionSpec
): void {
  const { size } = spec;

  for (let i = 0; i < size; i += 1) {
    setFunctionModule(modules, isFunction, 6, i, i % 2 === 0);
    setFunctionModule(modules, isFunction, i, 6, i % 2 === 0);
  }

  drawFinderPattern(modules, isFunction, 0, 0);
  drawFinderPattern(modules, isFunction, 0, size - 7);
  drawFinderPattern(modules, isFunction, size - 7, 0);

  for (const r of spec.alignmentCenters) {
    for (const c of spec.alignmentCenters) {
      const overlapsTopLeft = r < 9 && c < 9;
      const overlapsTopRight = r < 9 && c > size - 10;
      const overlapsBottomLeft = r > size - 10 && c < 9;
      if (!overlapsTopLeft && !overlapsTopRight && !overlapsBottomLeft) {
        drawAlignmentPattern(modules, isFunction, r, c);
      }
    }
  }

  // Reserve format info + dark module
  drawFormatBits(modules, isFunction, 0);
}

function computeFormatBits(mask: number): number {
  const data = (EC_LEVEL_M_BITS << 3) | (mask & 0b111);
  let rem = data << 10;
  for (let bit = 14; bit >= 10; bit -= 1) {
    if ((rem >>> bit) & 1) {
      rem ^= FORMAT_GENERATOR << (bit - 10);
    }
  }
  return ((data << 10) | rem) ^ FORMAT_MASK;
}

function drawFormatBits(
  modules: boolean[][],
  isFunction: boolean[][],
  mask: number
): void {
  const size = modules.length;
  const bits = computeFormatBits(mask);
  const bitAt = (index: number): boolean => ((bits >>> index) & 1) === 1;

  // Top-left around finder (MSB bit 14 -> LSB bit 0)
  for (let i = 0; i <= 5; i += 1) {
    setFunctionModule(modules, isFunction, 8, i, bitAt(14 - i));
  }
  setFunctionModule(modules, isFunction, 8, 7, bitAt(8));
  setFunctionModule(modules, isFunction, 8, 8, bitAt(7));
  setFunctionModule(modules, isFunction, 7, 8, bitAt(6));
  for (let i = 0; i <= 5; i += 1) {
    setFunctionModule(modules, isFunction, 5 - i, 8, bitAt(5 - i));
  }

  // Bottom-left (bits 14..8) + dark module + top-right (bits 7..0)
  for (let i = 0; i <= 6; i += 1) {
    setFunctionModule(modules, isFunction, size - 1 - i, 8, bitAt(14 - i));
  }
  setFunctionModule(modules, isFunction, size - 8, 8, true);
  for (let i = 0; i <= 7; i += 1) {
    setFunctionModule(modules, isFunction, 8, size - 8 + i, bitAt(7 - i));
  }
}

function placeDataCodewords(
  modules: boolean[][],
  isFunction: boolean[][],
  codewords: Uint8Array
): void {
  const size = modules.length;
  const totalBits = codewords.length * 8;
  let bitIndex = 0;
  let upward = true;

  for (let right = size - 1; right >= 1; right -= 2) {
    const colStart = right === 6 ? 5 : right;
    for (let step = 0; step < size; step += 1) {
      const row = upward ? size - 1 - step : step;
      for (let offset = 0; offset < 2; offset += 1) {
        const col = colStart - offset;
        if (isFunction[row]?.[col]) continue;
        let dark = false;
        if (bitIndex < totalBits) {
          const byte = codewords[bitIndex >>> 3] ?? 0;
          dark = ((byte >>> (7 - (bitIndex & 7))) & 1) === 1;
          bitIndex += 1;
        }
        const modRow = modules[row];
        if (modRow) modRow[col] = dark;
      }
    }
    if (right === 6) {
      right = 5;
    }
    upward = !upward;
  }
}

function shouldMaskInvert(mask: number, row: number, col: number): boolean {
  switch (mask) {
    case 0:
      return (row + col) % 2 === 0;
    case 1:
      return row % 2 === 0;
    case 2:
      return col % 3 === 0;
    case 3:
      return (row + col) % 3 === 0;
    case 4:
      return (Math.floor(row / 2) + Math.floor(col / 3)) % 2 === 0;
    case 5:
      return ((row * col) % 2) + ((row * col) % 3) === 0;
    case 6:
      return (((row * col) % 2) + ((row * col) % 3)) % 2 === 0;
    case 7:
      return (((row + col) % 2) + ((row * col) % 3)) % 2 === 0;
    default:
      return false;
  }
}

function applyMask(
  base: readonly (readonly boolean[])[],
  isFunction: readonly (readonly boolean[])[],
  mask: number
): boolean[][] {
  const size = base.length;
  const masked = createEmptyGrid(size);
  for (let r = 0; r < size; r += 1) {
    for (let c = 0; c < size; c += 1) {
      const val = base[r]?.[c] ?? false;
      const fn = isFunction[r]?.[c] ?? false;
      const targetRow = masked[r];
      if (targetRow) {
        targetRow[c] = fn ? val : shouldMaskInvert(mask, r, c) ? !val : val;
      }
    }
  }
  const fnCopy = isFunction.map((row) => [...row]);
  drawFormatBits(masked, fnCopy, mask);
  return masked;
}

function scoreLineRuns(line: readonly boolean[]): number {
  let penalty = 0;
  let runColor = line[0] ?? false;
  let runLen = 1;
  for (let i = 1; i < line.length; i += 1) {
    if (line[i] === runColor) {
      runLen += 1;
    } else {
      if (runLen >= 5) penalty += 3 + (runLen - 5);
      runColor = line[i] ?? false;
      runLen = 1;
    }
  }
  if (runLen >= 5) penalty += 3 + (runLen - 5);
  return penalty;
}

function matchesFinderLikePattern(
  line: readonly boolean[],
  start: number
): boolean {
  const p1 = [
    true,
    false,
    true,
    true,
    true,
    false,
    true,
    false,
    false,
    false,
    false,
  ];
  const p2 = [
    false,
    false,
    false,
    false,
    true,
    false,
    true,
    true,
    true,
    false,
    true,
  ];
  let m1 = true;
  let m2 = true;
  for (let i = 0; i < 11; i += 1) {
    const bit = line[start + i] ?? false;
    if (bit !== p1[i]) m1 = false;
    if (bit !== p2[i]) m2 = false;
  }
  return m1 || m2;
}

function computePenalty(modules: readonly (readonly boolean[])[]): number {
  const size = modules.length;
  let penalty = 0;
  let darkCount = 0;

  for (let r = 0; r < size; r += 1) {
    const row = modules[r] ?? [];
    penalty += scoreLineRuns(row);
    for (let c = 0; c <= size - 11; c += 1) {
      if (matchesFinderLikePattern(row, c)) penalty += 40;
    }
    for (let c = 0; c < size; c += 1) {
      if (row[c]) darkCount += 1;
    }
  }

  const colLine = new Array<boolean>(size);
  for (let c = 0; c < size; c += 1) {
    for (let r = 0; r < size; r += 1) {
      colLine[r] = modules[r]?.[c] ?? false;
    }
    penalty += scoreLineRuns(colLine);
    for (let r = 0; r <= size - 11; r += 1) {
      if (matchesFinderLikePattern(colLine, r)) penalty += 40;
    }
  }

  for (let r = 0; r < size - 1; r += 1) {
    for (let c = 0; c < size - 1; c += 1) {
      const color = modules[r]?.[c] ?? false;
      if (
        (modules[r]?.[c + 1] ?? false) === color &&
        (modules[r + 1]?.[c] ?? false) === color &&
        (modules[r + 1]?.[c + 1] ?? false) === color
      ) {
        penalty += 3;
      }
    }
  }

  const ratio = (darkCount * 100) / (size * size);
  const deviation = Math.floor(Math.abs(ratio - 50) / 5);
  penalty += deviation * 10;
  return penalty;
}

/**
 * Generates an ISO/IEC 18004 QR Code matrix (Byte mode, Error Correction Level M,
 * Versions 1–6) with a 4-module quiet zone.
 */
export function generateQrCodeMatrix(text: string): QrCodeMatrix {
  const encoded = new TextEncoder().encode(text);
  const spec = selectVersion(encoded.length);
  const codewords = buildFinalCodewords(encoded, spec);

  const baseModules = createEmptyGrid(spec.size);
  const isFunction = createEmptyGrid(spec.size);
  drawFunctionPatterns(baseModules, isFunction, spec);
  placeDataCodewords(baseModules, isFunction, codewords);

  let bestModules = applyMask(baseModules, isFunction, 0);
  let bestPenalty = computePenalty(bestModules);
  for (let mask = 1; mask < 8; mask += 1) {
    const candidate = applyMask(baseModules, isFunction, mask);
    const penalty = computePenalty(candidate);
    if (penalty < bestPenalty) {
      bestPenalty = penalty;
      bestModules = candidate;
    }
  }

  return {
    version: spec.version,
    size: spec.size,
    quietZone: QUIET_ZONE_MODULES,
    modules: bestModules,
  };
}

/**
 * Converts a QR matrix into a single compact SVG path string with horizontal
 * run-length merging for crisp rendering and minimal DOM size.
 */
export function qrMatrixToSvgPath(qr: QrCodeMatrix): string {
  const q = qr.quietZone;
  const parts: string[] = [];
  for (let r = 0; r < qr.size; r += 1) {
    const row = qr.modules[r];
    if (!row) continue;
    let c = 0;
    while (c < qr.size) {
      if (!row[c]) {
        c += 1;
        continue;
      }
      const start = c;
      while (c < qr.size && row[c]) {
        c += 1;
      }
      const runWidth = c - start;
      parts.push(`M${start + q} ${r + q}h${runWidth}v1h-${runWidth}z`);
    }
  }
  return parts.join('');
}
