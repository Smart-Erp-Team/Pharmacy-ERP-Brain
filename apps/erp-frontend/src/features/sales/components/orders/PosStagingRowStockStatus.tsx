import { AlertTriangle } from 'lucide-react';
import { Badge } from '../../../../components/ui/Badge';
import { useAuth } from '../../../../hooks/useAuth';
import { useInventorySummaryLookup } from '../../../../lib/api/inventorySummary';
import { formatQuantity } from '../../../../lib/formatCurrencyAmount';
import { roundQuantity4 } from '../../schemas/salesOrderSchema';

export interface PosStagingRowStockStatusProps {
  mode: 'badge' | 'warning';
  branchId: string;
  productId: string;
  fallbackBaseUom: string;
  enteredQty?: number | null;
  conversionToBase?: number;
  displayUnitCode?: string;
}

export function PosStagingRowStockStatus({
  mode,
  branchId,
  productId,
  fallbackBaseUom,
  enteredQty = null,
  conversionToBase = 1,
  displayUnitCode,
}: PosStagingRowStockStatusProps) {
  const { can } = useAuth();
  const canReadInventory = can('inventory:read');
  const trimmedBranchId = branchId.trim();
  const summaryQuery = useInventorySummaryLookup(
    { branch_id: trimmedBranchId, product_id: productId },
    { enabled: Boolean(trimmedBranchId) && canReadInventory }
  );

  if (!canReadInventory || !trimmedBranchId || !summaryQuery.data) {
    return null;
  }

  const available = summaryQuery.data.total_available_qty_base;
  const baseUom = summaryQuery.data.base_uom_code || fallbackBaseUom;
  const safeConversion =
    Number.isFinite(conversionToBase) && conversionToBase > 0
      ? conversionToBase
      : 1;
  const showConverted = Boolean(displayUnitCode) && safeConversion !== 1;
  const availableInUnit = showConverted
    ? Math.floor((available / safeConversion) * 10000) / 10000
    : available;
  const badgeUnit = showConverted ? displayUnitCode : baseUom;

  if (mode === 'badge') {
    const isOutOfStock = available <= 0;
    return (
      <Badge variant={isOutOfStock ? 'danger' : 'success'}>
        {isOutOfStock
          ? 'Out of stock'
          : `${formatQuantity(availableInUnit)} ${badgeUnit} in stock`}
      </Badge>
    );
  }

  if (enteredQty === null || enteredQty <= 0) {
    return null;
  }

  const requestedBase = roundQuantity4(enteredQty * safeConversion);
  if (requestedBase <= available + 1e-9) {
    return null;
  }

  const shortageText = showConverted
    ? available <= 0
      ? `No sellable stock available in this branch (${formatQuantity(enteredQty)} ${displayUnitCode} requested).`
      : `Only ${formatQuantity(availableInUnit)} ${displayUnitCode} available in stock.`
    : available <= 0
      ? `No sellable stock available in this branch (${formatQuantity(requestedBase)} ${baseUom} requested).`
      : `Requested ${formatQuantity(requestedBase)} ${baseUom} exceeds available branch stock (${formatQuantity(available)} ${baseUom}).`;

  return (
    <p
      role="alert"
      className="border-warning/30 bg-warning-soft text-warning text-caption flex items-center gap-1.5 rounded-sm border px-2.5 py-1.5 font-medium"
    >
      <AlertTriangle className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
      <span>{shortageText}</span>
    </p>
  );
}
