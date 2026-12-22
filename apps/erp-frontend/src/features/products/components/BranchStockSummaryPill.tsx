import { Package } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { useInventorySummaryLookup } from '../../../lib/api/inventorySummary';
import { formatQuantity } from '../../../lib/formatCurrencyAmount';

export interface BranchStockSummaryPillProps {
  branchId: string;
  productId: string;
  baseUomCode: string;
  enabled: boolean;
}

export function BranchStockSummaryPill({
  branchId,
  productId,
  baseUomCode,
  enabled,
}: BranchStockSummaryPillProps) {
  const summaryQuery = useInventorySummaryLookup(
    { branch_id: branchId, product_id: productId },
    { enabled: enabled && Boolean(branchId.trim()) }
  );

  if (!enabled || !branchId.trim()) {
    return null;
  }

  if (summaryQuery.isPending) {
    return (
      <Badge variant="neutral">
        <Package className="h-3.5 w-3.5" aria-hidden="true" />
        Loading current branch stock...
      </Badge>
    );
  }

  if (summaryQuery.isError || !summaryQuery.data) {
    return (
      <Badge variant="warning">
        <Package className="h-3.5 w-3.5" aria-hidden="true" />
        Current branch stock unavailable
      </Badge>
    );
  }

  const { total_on_hand_qty_base, total_available_qty_base, base_uom_code } =
    summaryQuery.data;
  const uom = base_uom_code || baseUomCode;

  return (
    <Badge
      variant={total_available_qty_base > 0 ? 'success' : 'danger'}
      className="tabular-nums"
    >
      <Package className="h-3.5 w-3.5" aria-hidden="true" />
      Current branch stock: On-hand {formatQuantity(total_on_hand_qty_base)} ·
      Available {formatQuantity(total_available_qty_base)} {uom}
    </Badge>
  );
}
