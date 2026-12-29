import { ArrowRight } from 'lucide-react';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import type { BrainReorderRuleArgs } from '../../../lib/api/brainSchemas';
import { formatReorderBaseDisplay } from '../../../lib/formatters/reorderUnitMath';
import type { Product, ReorderRule } from '../../../types/api';

export interface ProposalDiffTableProps {
  readonly suggested: BrainReorderRuleArgs;
  readonly currentRule: ReorderRule | null | undefined;
  readonly isLoadingCurrent?: boolean;
  readonly currentLoadError?: boolean;
  readonly product?: Pick<Product, 'base_uom_code' | 'uoms'> | null;
}

function formatThreshold(
  value: number | null,
  nullLabel: string,
  product?: Pick<Product, 'base_uom_code' | 'uoms'> | null
): string {
  return value === null ? nullLabel : formatReorderBaseDisplay(value, product);
}

/**
 * Compact Before -> After ERP vs AI reorder rule comparison table.
 * Shows base units plus pack equivalents via `formatReorderBaseDisplay`.
 */
export function ProposalDiffTable({
  suggested,
  currentRule,
  isLoadingCurrent = false,
  currentLoadError = false,
  product,
}: ProposalDiffTableProps) {
  const rows = [
    {
      key: 'reorder_point',
      label: 'Reorder Point',
      currentValue: currentRule?.reorder_point_base,
      suggestedValue: suggested.reorder_point_base,
      nullLabel: 'Not set',
    },
    {
      key: 'reorder_quantity',
      label: 'Reorder Quantity',
      currentValue: currentRule?.reorder_quantity_base,
      suggestedValue: suggested.reorder_quantity_base,
      nullLabel: 'Not set',
    },
    {
      key: 'max_quantity',
      label: 'Max Stock Cap',
      currentValue: currentRule?.max_quantity_base,
      suggestedValue: suggested.max_quantity_base,
      nullLabel: 'No cap',
    },
  ] as const;

  return (
    <div className="border-border overflow-hidden rounded-md border">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Field</TableHead>
            <TableHead numeric>Current ERP</TableHead>
            <TableHead numeric>AI Suggestion</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((row) => {
            const isChanged =
              !isLoadingCurrent &&
              !currentLoadError &&
              row.currentValue !== row.suggestedValue;

            return (
              <TableRow key={row.key}>
                <TableCell className="font-semibold">{row.label}</TableCell>
                <TableCell numeric className="text-text-secondary">
                  {isLoadingCurrent ? (
                    <Skeleton className="ml-auto h-4 w-24" />
                  ) : currentLoadError ? (
                    <span className="text-text-muted italic">Unavailable</span>
                  ) : currentRule === null || row.currentValue === undefined ? (
                    <span className="text-text-muted">Not set</span>
                  ) : (
                    formatThreshold(row.currentValue, row.nullLabel, product)
                  )}
                </TableCell>
                <TableCell numeric>
                  <span
                    className={`inline-flex items-center justify-end gap-1.5 ${isChanged ? 'text-ai font-semibold' : 'text-text'}`}
                  >
                    <ArrowRight
                      className="text-text-muted h-3.5 w-3.5 shrink-0"
                      aria-hidden="true"
                    />
                    {formatThreshold(
                      row.suggestedValue,
                      row.nullLabel,
                      product
                    )}
                  </span>
                </TableCell>
              </TableRow>
            );
          })}
        </TableBody>
      </Table>
    </div>
  );
}
