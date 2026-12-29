import { useState } from 'react';
import { ChevronDown, ChevronRight } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type {
  BrainInsight,
  BrainUpsertReorderRuleRecommendation,
} from '../../../lib/api/brainSchemas';
import { formatBrainStockBadgeLabel } from '../../../lib/formatters/brainLabels';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import type { InventoryStockStatusFilter } from '../../../types/api';
import { summarizeAverageCost } from '../hooks/useInventoryBranchState';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';
import { StockBalanceAiDetail } from './StockBalanceAiDetail';
import {
  StockBalanceBatchTable,
  type StockBalanceBatchItem,
} from './StockBalanceBatchTable';
import { StockBalanceBranchTotals } from './StockBalanceBranchTotals';

export interface StockBalanceProductRowProps {
  productId: string;
  items: readonly StockBalanceBatchItem[];
  expanded: boolean;
  stockStatus?: InventoryStockStatusFilter | '';
  onToggleExpand: () => void;
  aiInsight?: BrainInsight;
  canApproveAi?: boolean;
  productsPath?: string;
  onReviewAiRecommendation?: (
    recommendation: BrainUpsertReorderRuleRecommendation
  ) => void;
}

export function StockBalanceProductRow({
  productId,
  items,
  expanded,
  stockStatus = '',
  onToggleExpand,
  aiInsight,
  canApproveAi = false,
  productsPath,
  onReviewAiRecommendation,
}: StockBalanceProductRowProps) {
  const [showDepleted, setShowDepleted] = useState(false);
  const first = items[0]?.balance;
  const fallback = formatFallbackEntityLabel('product', productId);
  const productName = first?.product_name ?? fallback.label;
  const baseUomCode = first?.base_uom_code;
  const depletedCount = items.filter(
    (i) => i.balance.on_hand_qty_base === 0
  ).length;
  const hideDepleted =
    stockStatus !== 'OUT_OF_STOCK' &&
    depletedCount > 0 &&
    depletedCount < items.length;
  const visibleItems =
    hideDepleted && !showDepleted
      ? items.filter((i) => i.balance.on_hand_qty_base !== 0)
      : items;
  const Chevron = expanded ? ChevronDown : ChevronRight;

  return (
    <>
      <TableRow>
        <TableCell>
          <button
            type="button"
            onClick={onToggleExpand}
            aria-expanded={expanded}
            aria-label={`Toggle batch breakdown for ${productName}`}
            className="focus-visible:ring-primary/40 group flex w-full cursor-pointer items-center gap-2 rounded-sm text-left focus-visible:ring-2 focus-visible:outline-none"
          >
            <span className="text-text-muted group-hover:text-text group-hover:bg-background inline-flex h-7 w-7 shrink-0 items-center justify-center rounded-sm transition-colors">
              <Chevron className="h-4 w-4" aria-hidden="true" />
            </span>
            <div className="flex flex-col gap-0.5">
              <span
                className="group-hover:text-primary font-semibold transition-colors"
                title={first?.product_name ? undefined : fallback.title}
              >
                {productName}
              </span>
              <div className="flex flex-wrap items-center gap-1.5">
                {first?.product_sku ? (
                  <span className="text-caption text-text-muted font-mono">
                    {first.product_sku}
                  </span>
                ) : null}
                {baseUomCode ? (
                  <Badge variant="neutral">{baseUomCode}</Badge>
                ) : null}
                {aiInsight ? (
                  <Badge variant="ai">
                    {formatBrainStockBadgeLabel(aiInsight)}
                  </Badge>
                ) : null}
                <span className="text-caption text-text-muted">
                  {items.length} {items.length === 1 ? 'batch' : 'batches'}
                </span>
              </div>
            </div>
          </button>
        </TableCell>
        <TableCell numeric className="font-semibold tabular-nums">
          {formatNumericDisplay(
            items.reduce((s, i) => s + i.balance.on_hand_qty_base, 0)
          )}
        </TableCell>
        <TableCell numeric className="font-semibold tabular-nums">
          {formatNumericDisplay(
            items.reduce((s, i) => s + i.balance.available_qty_base, 0)
          )}
        </TableCell>
        <TableCell numeric className="tabular-nums">
          {summarizeAverageCost(items)}
        </TableCell>
      </TableRow>
      {expanded ? (
        <tr className="border-border bg-background/60 border-b">
          <td colSpan={4} className="px-4 py-3">
            <div className="border-border bg-surface rounded-md border p-3.5 shadow-xs">
              {aiInsight ? (
                <StockBalanceAiDetail
                  insight={aiInsight}
                  baseUomCode={baseUomCode}
                  productsPath={productsPath}
                  canApprove={canApproveAi}
                  onReviewRecommendation={onReviewAiRecommendation}
                />
              ) : null}
              <StockBalanceBranchTotals
                branchId={first?.branch_id ?? ''}
                productId={productId}
                baseUomCode={baseUomCode}
              />
              <StockBalanceBatchTable
                items={visibleItems}
                productId={productId}
                branchId={first?.branch_id ?? ''}
              />
              {hideDepleted ? (
                <div className="mt-2.5 flex justify-end">
                  <Button
                    variant="ghost"
                    size="xs"
                    onClick={() => setShowDepleted((prev) => !prev)}
                  >
                    {showDepleted
                      ? `Hide empty batches (${depletedCount})`
                      : `Show empty batches (${depletedCount})`}
                  </Button>
                </div>
              ) : null}
            </div>
          </td>
        </tr>
      ) : null}
    </>
  );
}
