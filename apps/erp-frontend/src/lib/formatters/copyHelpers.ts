export type FallbackEntityKind = 'branch' | 'product' | 'employee' | 'unit';

export interface FallbackEntityLabel {
  readonly label: string;
  readonly title?: string;
}

const FALLBACK_LABELS: Readonly<Record<FallbackEntityKind, string>> = {
  branch: 'Selected branch',
  product: 'Unknown medicine',
  employee: 'Staff member',
  unit: 'Unit',
};

/**
 * Returns a calm plain-language fallback label for missing entity names,
 * placing the raw identifier in the optional `title` tooltip only.
 */
export function formatFallbackEntityLabel(
  kind: FallbackEntityKind,
  id?: string | null
): FallbackEntityLabel {
  const label = FALLBACK_LABELS[kind];
  const trimmedId = id?.trim();
  return trimmedId ? { label, title: trimmedId } : { label };
}
