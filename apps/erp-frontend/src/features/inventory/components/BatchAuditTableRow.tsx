import { Badge } from '../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { getBatchQualityLabel } from '../../../lib/formatters/enumLabels';
import type { InventoryBatch, Product } from '../../../types/api';
import {
  BATCH_QUALITY_BADGE_VARIANT,
  isBatchExpired,
  isNonLotBatchNumber,
} from '../hooks/useInventoryBranchState';

export interface BatchAuditTableRowProps {
  batch: InventoryBatch;
  product: Product | undefined;
}

export function BatchAuditTableRow({
  batch,
  product,
}: BatchAuditTableRowProps) {
  const isNonLot = isNonLotBatchNumber(batch.batch_number);
  const expired = isBatchExpired(batch);
  const fallbackProduct = formatFallbackEntityLabel(
    'product',
    batch.product_id
  );
  const productName = product?.name ?? fallbackProduct.label;
  const productTitle = product ? undefined : fallbackProduct.title;

  return (
    <TableRow className={expired ? 'bg-danger-soft/40' : undefined}>
      <TableCell className="font-mono font-semibold">
        {batch.batch_number}
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-0.5">
          <span className="text-text font-medium" title={productTitle}>
            {productName}
          </span>
          {product?.sku ? (
            <span className="text-caption text-text-muted font-mono">
              {product.sku}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell className="text-text-secondary tabular-nums">
        {isNonLot ? '—' : (batch.manufactured_on ?? '—')}
      </TableCell>
      <TableCell className="tabular-nums">
        {isNonLot ? (
          <span className="text-text-muted">—</span>
        ) : batch.expires_on ? (
          <span className={expired ? 'text-danger font-semibold' : 'text-text'}>
            {batch.expires_on}
          </span>
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell>
        <Badge variant={BATCH_QUALITY_BADGE_VARIANT[batch.quality_status]}>
          {getBatchQualityLabel(batch.quality_status)}
        </Badge>
      </TableCell>
      <TableCell className="text-text-secondary tabular-nums">
        {formatUtcTimestamp(batch.updated_at)}
      </TableCell>
    </TableRow>
  );
}
