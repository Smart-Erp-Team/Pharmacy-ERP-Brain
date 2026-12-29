/**
 * Pure TypeScript ISO/IEC 15417 Code 128 Auto linear barcode encoder.
 *
 * Uses Code Set B for printable ASCII (0x20..0x7E) with automatic switching to
 * Code Set C for even-length digit runs (>= 4 consecutive digits, or an exact
 * 2-digit string) so long invoice timestamps compress to half width on 58mm/80mm
 * thermal receipt paper.
 */

export const CODE128_QUIET_ZONE_MODULES = 10;
export const CODE128_CODE_C = 99;
export const CODE128_CODE_B = 100;
export const CODE128_START_A = 103;
export const CODE128_START_B = 104;
export const CODE128_START_C = 105;
export const CODE128_STOP = 106;

/**
 * ISO/IEC 15417 Table 1 module-width patterns for symbol values 0..106.
 * Indices 0..105 have 6 alternating bar/space widths summing to 11 modules.
 * Index 106 (Stop) has 7 alternating bar/space widths summing to 13 modules.
 */
export const CODE128_PATTERNS: readonly string[] = [
  '212222', // 0
  '222122', // 1
  '222221', // 2
  '121223', // 3
  '121322', // 4
  '131222', // 5
  '122213', // 6
  '122312', // 7
  '132212', // 8
  '221213', // 9
  '221312', // 10
  '231212', // 11
  '112232', // 12
  '122132', // 13
  '122231', // 14
  '113222', // 15
  '123122', // 16
  '123221', // 17
  '223211', // 18
  '221132', // 19
  '221231', // 20
  '213212', // 21
  '223112', // 22
  '312131', // 23
  '311222', // 24
  '321122', // 25
  '321221', // 26
  '312212', // 27
  '322112', // 28
  '322211', // 29
  '212123', // 30
  '212321', // 31
  '232121', // 32
  '111323', // 33
  '131123', // 34
  '131321', // 35
  '112313', // 36
  '132113', // 37
  '132311', // 38
  '211313', // 39
  '231113', // 40
  '231311', // 41
  '112133', // 42
  '112331', // 43
  '132131', // 44
  '113123', // 45
  '113321', // 46
  '133121', // 47
  '313121', // 48
  '211331', // 49
  '231131', // 50
  '213113', // 51
  '213311', // 52
  '213131', // 53
  '311123', // 54
  '311321', // 55
  '331121', // 56
  '312113', // 57
  '312311', // 58
  '332111', // 59
  '314111', // 60
  '221411', // 61
  '431111', // 62
  '111224', // 63
  '111422', // 64
  '121124', // 65
  '121421', // 66
  '141122', // 67
  '141221', // 68
  '112214', // 69
  '112412', // 70
  '122114', // 71
  '122411', // 72
  '142112', // 73
  '142211', // 74
  '241211', // 75
  '221114', // 76
  '413111', // 77
  '241112', // 78
  '134111', // 79
  '111242', // 80
  '121142', // 81
  '121241', // 82
  '114212', // 83
  '124112', // 84
  '124211', // 85
  '411212', // 86
  '421112', // 87
  '421211', // 88
  '212141', // 89
  '214121', // 90
  '412121', // 91
  '111143', // 92
  '111341', // 93
  '131141', // 94
  '114113', // 95
  '114311', // 96
  '411113', // 97
  '411311', // 98
  '113141', // 99  (Code C)
  '114131', // 100 (Code B)
  '311141', // 101 (Code A)
  '411131', // 102 (FNC1)
  '211412', // 103 (Start A)
  '211214', // 104 (Start B)
  '211232', // 105 (Start C)
  '2331112', // 106 (Stop)
] as const;

export interface Code128Bar {
  readonly x: number;
  readonly width: number;
}

export interface Code128Encoding {
  readonly text: string;
  readonly codeValues: readonly number[];
  readonly checkDigit: number;
  readonly quietZone: number;
  readonly symbolModules: number;
  readonly totalModules: number;
  readonly bars: readonly Code128Bar[];
  readonly binary: string;
}

type CodeSet = 'B' | 'C';

function isAsciiDigit(charCode: number): boolean {
  return charCode >= 48 && charCode <= 57;
}

function countConsecutiveDigits(text: string, startIndex: number): number {
  let count = 0;
  while (
    startIndex + count < text.length &&
    isAsciiDigit(text.charCodeAt(startIndex + count))
  ) {
    count += 1;
  }
  return count;
}

function assertPrintableAscii(text: string): void {
  if (text.length === 0) {
    throw new RangeError('Code 128 input must not be empty.');
  }
  for (let i = 0; i < text.length; i += 1) {
    const code = text.charCodeAt(i);
    if (code < 32 || code > 126) {
      throw new RangeError(
        `Code 128 supports printable ASCII characters (32..126); received code ${code} at index ${i}.`
      );
    }
  }
}

function buildCodeValues(text: string): {
  readonly codeValues: readonly number[];
  readonly checkDigit: number;
} {
  const leadingDigits = countConsecutiveDigits(text, 0);
  const startInC =
    leadingDigits >= 4 || (leadingDigits === 2 && text.length === 2);

  const values: number[] = [startInC ? CODE128_START_C : CODE128_START_B];
  let mode: CodeSet = startInC ? 'C' : 'B';
  let index = 0;

  while (index < text.length) {
    if (mode === 'C') {
      if (countConsecutiveDigits(text, index) >= 2) {
        const pair =
          (text.charCodeAt(index) - 48) * 10 +
          (text.charCodeAt(index + 1) - 48);
        values.push(pair);
        index += 2;
      } else {
        values.push(CODE128_CODE_B);
        mode = 'B';
      }
    } else {
      const digits = countConsecutiveDigits(text, index);
      if (digits >= 4) {
        if (digits % 2 === 1) {
          values.push(text.charCodeAt(index) - 32);
          index += 1;
        } else {
          values.push(CODE128_CODE_C);
          mode = 'C';
        }
      } else {
        values.push(text.charCodeAt(index) - 32);
        index += 1;
      }
    }
  }

  let weightedSum = values[0] ?? 0;
  for (let pos = 1; pos < values.length; pos += 1) {
    weightedSum += (values[pos] ?? 0) * pos;
  }
  const checkDigit = weightedSum % 103;
  values.push(checkDigit, CODE128_STOP);

  return { codeValues: values, checkDigit };
}

/**
 * Encodes printable ASCII text into an ISO/IEC 15417 Code 128 linear barcode
 * with 10-module left and right quiet zones.
 */
export function encodeCode128(text: string): Code128Encoding {
  assertPrintableAscii(text);
  const { codeValues, checkDigit } = buildCodeValues(text);

  const quietZone = CODE128_QUIET_ZONE_MODULES;
  const bars: Code128Bar[] = [];
  const binaryParts: string[] = ['0'.repeat(quietZone)];
  let cursor = quietZone;

  for (const value of codeValues) {
    const pattern = CODE128_PATTERNS[value];
    if (!pattern) {
      throw new RangeError(`Invalid Code 128 symbol value: ${value}.`);
    }
    for (let el = 0; el < pattern.length; el += 1) {
      const width = pattern.charCodeAt(el) - 48;
      if (el % 2 === 0) {
        bars.push({ x: cursor, width });
        binaryParts.push('1'.repeat(width));
      } else {
        binaryParts.push('0'.repeat(width));
      }
      cursor += width;
    }
  }

  binaryParts.push('0'.repeat(quietZone));
  const symbolModules = cursor - quietZone;
  const totalModules = symbolModules + quietZone * 2;

  return {
    text,
    codeValues,
    checkDigit,
    quietZone,
    symbolModules,
    totalModules,
    bars,
    binary: binaryParts.join(''),
  };
}

/**
 * Converts a Code 128 encoding into a compact SVG `<path>` string drawing all
 * vertical black bars across `0..barHeight` within the `0..totalModules` viewBox.
 */
export function code128ToSvgPath(
  encoding: Code128Encoding,
  barHeight = 46
): string {
  if (!Number.isFinite(barHeight) || barHeight <= 0) {
    throw new RangeError('Barcode height must be a positive finite number.');
  }
  const commands: string[] = [];
  for (const bar of encoding.bars) {
    commands.push(`M${bar.x} 0h${bar.width}v${barHeight}h-${bar.width}Z`);
  }
  return commands.join('');
}
