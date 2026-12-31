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
import type { Product, ReorderRule } from '../../../types/api';
import {
  formatDeltaPill,
  formatProposalThreshold,
  resolveDiffDirection,
} from './proposalDiffHelpers';

export interface ProposalDiffTableProps {
  readonly suggested: BrainReorderRuleArgs;
  readonly currentRule: ReorderRule | null | undefined;
  readonly isLoadingCurrent?: boolean;
  readonly currentLoadError?: boolean;
  readonly product?: Pick<Product, 'base_uom_code' | 'uoms'> | null;
}

/**
 * Scannable Before -> After ERP vs AI reorder rule comparison table with
 * semantic green/amber delta styling and strict `tabular-nums` alignment.
 */
export function ProposalDiffTable({
  suggested,
  currentRule,
  isLoadingCurrent = false,
  currentLoadError = false,
  product,
}: ProposalDiffTableProps) {
  const canCompare = !isLoadingCurrent && !currentLoadError;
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
    <div className="border-border overflow-hidden rounded-lg border shadow-xs">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Rule Parameter</TableHead>
            <TableHead numeric>Current ERP</TableHead>
            <TableHead numeric>AI Suggestion</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((row) => {
            const dir = resolveDiffDirection(
              row.currentValue,
              row.suggestedValue,
              canCompare
            );
            const delta = formatDeltaPill(
              row.currentValue,
              row.suggestedValue,
              dir
            );
            const valueTone =
              dir === 'increase'
                ? 'text-success font-semibold'
                : dir === 'decrease'
                  ? 'text-warning font-semibold'
                  : 'text-text-secondary';
            const pillTone =
              dir === 'increase'
                ? 'border-success/25 bg-success-soft text-success'
                : 'border-warning/25 bg-warning-soft text-warning';

            return (
              <TableRow key={row.key}>
                <TableCell className="text-text font-medium">
                  {row.label}
                </TableCell>
                <TableCell numeric className="text-text-secondary tabular-nums">
                  {isLoadingCurrent ? (
                    <Skeleton className="ml-auto h-4 w-24" />
                  ) : currentLoadError ? (
                    <span className="text-text-muted italic">Unavailable</span>
                  ) : currentRule === null || row.currentValue === undefined ? (
                    <span className="text-text-muted">Not set</span>
                  ) : (
                    formatProposalThreshold(
                      row.currentValue,
                      row.nullLabel,
                      product
                    )
                  )}
                </TableCell>
                <TableCell numeric className="tabular-nums">
                  <span
                    className={`inline-flex items-center justify-end gap-1.5 ${valueTone}`}
                  >
                    <ArrowRight
                      className="text-text-muted h-3.5 w-3.5 shrink-0"
                      aria-hidden="true"
                    />
                    <span>
                      {formatProposalThreshold(
                        row.suggestedValue,
                        row.nullLabel,
                        product
                      )}
                    </span>
                    {delta ? (
                      <span
                        className={`text-micro rounded-full border px-1.5 py-0.5 font-semibold tabular-nums ${pillTone}`}
                      >
                        {delta}
                      </span>
                    ) : null}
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
