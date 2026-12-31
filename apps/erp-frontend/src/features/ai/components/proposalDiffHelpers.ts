import { formatReorderBaseDisplay } from '../../../lib/formatters/reorderUnitMath';
import type { Product } from '../../../types/api';

export type DiffDirection = 'unchanged' | 'increase' | 'decrease';

export function formatProposalThreshold(
  value: number | null,
  nullLabel: string,
  product?: Pick<Product, 'base_uom_code' | 'uoms'> | null
): string {
  return value === null ? nullLabel : formatReorderBaseDisplay(value, product);
}

export function resolveDiffDirection(
  currentValue: number | null | undefined,
  suggestedValue: number | null,
  canCompare: boolean
): DiffDirection {
  if (!canCompare || currentValue === suggestedValue) return 'unchanged';
  if (suggestedValue === null) return 'decrease';
  if (currentValue === null || currentValue === undefined) return 'increase';
  return suggestedValue > currentValue ? 'increase' : 'decrease';
}

export function formatDeltaPill(
  currentValue: number | null | undefined,
  suggestedValue: number | null,
  direction: DiffDirection
): string | null {
  if (direction === 'unchanged') return null;
  if (suggestedValue === null) return 'Removed';
  if (currentValue === null || currentValue === undefined) return 'New';
  const diff = suggestedValue - currentValue;
  return diff > 0 ? `+${diff}` : String(diff);
}
