export function toFiniteOrNull(
  value: number | null | undefined
): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

export function normalizeConfidenceRange(
  lowerBound: number | null | undefined,
  upperBound: number | null | undefined
): [number, number] | null {
  const lower = toFiniteOrNull(lowerBound);
  const upper = toFiniteOrNull(upperBound);

  return lower !== null && upper !== null
    ? [Math.min(lower, upper), Math.max(lower, upper)]
    : null;
}
