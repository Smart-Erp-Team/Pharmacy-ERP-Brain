import { useState } from 'react';
import { StockBalanceBranchTotals } from './StockBalanceBranchTotals';
import { summarizeAverageCost } from '../hooks/useInventoryBranchState';
import { ChevronDown, ChevronRight } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type { InventoryStockStatusFilter } from '../../../types/api';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';
import {
  StockBalanceBatchTable,
  type StockBalanceBatchItem,
} from './StockBalanceBatchTable';

export interface StockBalanceProductRowProps {
  productId: string;
  items: readonly StockBalanceBatchItem[];
  expanded: boolean;
  stockStatus?: InventoryStockStatusFilter | '';
  onToggleExpand: () => void;
}

export function StockBalanceProductRow({
  productId,
  items,
  expanded,
  stockStatus = '',
  onToggleExpand,
}: StockBalanceProductRowProps) {
  const [showDepleted, setShowDepleted] = useState(false);
  const firstBalance = items[0]?.balance;
  const fallbackProduct = formatFallbackEntityLabel('product', productId);
  const productName = firstBalance?.product_name ?? fallbackProduct.label;
  const productTitle = firstBalance?.product_name
    ? undefined
    : fallbackProduct.title;
  const productSku = firstBalance?.product_sku;
  const baseUomCode = firstBalance?.base_uom_code;

  const totalOnHand = formatNumericDisplay(
    items.reduce((sum, item) => sum + item.balance.on_hand_qty_base, 0)
  );
  const totalAvailable = formatNumericDisplay(
    items.reduce((sum, item) => sum + item.balance.available_qty_base, 0)
  );
  const averageCostSummary = summarizeAverageCost(items);

  const depletedLots = items.filter(
    (item) => item.balance.on_hand_qty_base === 0
  );
  const hideDepletedByDefault =
    stockStatus !== 'OUT_OF_STOCK' &&
    depletedLots.length > 0 &&
    depletedLots.length < items.length;
  const visibleItems =
    hideDepletedByDefault && !showDepleted
      ? items.filter((item) => item.balance.on_hand_qty_base !== 0)
      : items;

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
              {expanded ? (
                <ChevronDown className="h-4 w-4" aria-hidden="true" />
              ) : (
                <ChevronRight className="h-4 w-4" aria-hidden="true" />
              )}
            </span>
            <div className="flex flex-col gap-0.5">
              <span
                className="group-hover:text-primary font-semibold transition-colors"
                title={productTitle}
              >
                {productName}
              </span>
              <div className="flex flex-wrap items-center gap-1.5">
                {productSku ? (
                  <span className="text-caption text-text-muted font-mono">
                    {productSku}
                  </span>
                ) : null}
                {baseUomCode ? (
                  <Badge variant="neutral">{baseUomCode}</Badge>
                ) : null}
                <span className="text-caption text-text-muted">
                  {items.length} {items.length === 1 ? 'batch' : 'batches'}
                </span>
              </div>
            </div>
          </button>
        </TableCell>
        <TableCell numeric className="font-semibold tabular-nums">
          {totalOnHand}
        </TableCell>
        <TableCell numeric className="font-semibold tabular-nums">
          {totalAvailable}
        </TableCell>
        <TableCell numeric className="tabular-nums">
          {averageCostSummary}
        </TableCell>
      </TableRow>
      {expanded ? (
        <tr className="border-border bg-background/60 border-b">
          <td colSpan={4} className="px-4 py-3">
            <div className="border-border bg-surface rounded-md border p-3.5 shadow-xs">
              <StockBalanceBranchTotals
                branchId={firstBalance?.branch_id ?? ''}
                productId={productId}
                baseUomCode={baseUomCode}
              />
              <StockBalanceBatchTable
                items={visibleItems}
                productId={productId}
                branchId={firstBalance?.branch_id ?? ''}
              />
              {hideDepletedByDefault ? (
                <div className="mt-2.5 flex justify-end">
                  <Button
                    variant="ghost"
                    size="xs"
                    onClick={() => setShowDepleted((prev) => !prev)}
                  >
                    {showDepleted
                      ? `Hide empty batches (${depletedLots.length})`
                      : `Show empty batches (${depletedLots.length})`}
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
