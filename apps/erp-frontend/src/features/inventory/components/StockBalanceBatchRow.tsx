import { Badge } from '../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../components/ui/Table';
import { formatIsoDate } from '../../../lib/dateUtils';
import {
  getBatchQualityLabel,
  getLocationTypeLabel,
} from '../../../lib/formatters/enumLabels';
import {
  BATCH_QUALITY_BADGE_VARIANT,
  isBalanceExpired,
  isNonLotBatchNumber,
  LOCATION_TYPE_BADGE_VARIANT,
  type GroupedBalanceItem,
} from '../hooks/useInventoryBranchState';
import {
  formatNumericDisplay,
  formatUnitCost,
} from '../schemas/inventoryAdjustmentSchema';

export interface StockBalanceBatchRowProps {
  readonly item: GroupedBalanceItem;
  readonly today: string | undefined;
  readonly cutoff: number | null;
}

export function StockBalanceBatchRow({
  item,
  today,
  cutoff,
}: StockBalanceBatchRowProps) {
  const { balance, location } = item;
  const isNonLot = isNonLotBatchNumber(balance.batch_number);
  const expiresOn = isNonLot ? null : balance.expires_on;
  const isExpired = today
    ? isBalanceExpired(balance, expiresOn, today)
    : balance.quality_status === 'EXPIRED';
  const isNearing = Boolean(
    !isExpired &&
    expiresOn &&
    cutoff !== null &&
    Date.parse(expiresOn) <= cutoff
  );
  const isDepleted = balance.on_hand_qty_base === 0;
  const rowColor = isExpired
    ? 'bg-danger-soft/40'
    : isNearing
      ? 'bg-warning-soft/40'
      : 'bg-surface';
  const rowClass = `${rowColor} ${isDepleted ? 'opacity-70' : ''}`.trim();

  return (
    <TableRow className={rowClass}>
      <TableCell>
        <div className="flex flex-wrap items-center gap-1.5">
          <span className="font-medium">
            {location?.name ?? balance.location_code}
          </span>
          <span className="text-caption text-text-muted font-mono">
            {balance.location_code}
          </span>
          <Badge variant={LOCATION_TYPE_BADGE_VARIANT[balance.location_type]}>
            {getLocationTypeLabel(balance.location_type)}
          </Badge>
        </div>
      </TableCell>
      <TableCell>
        {isNonLot ? (
          <Badge variant="neutral">No batch</Badge>
        ) : (
          <span className="font-mono">{balance.batch_number}</span>
        )}
      </TableCell>
      <TableCell className="tabular-nums">
        {balance.manufactured_on ? (
          formatIsoDate(balance.manufactured_on, '—')
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell className="tabular-nums">
        <div className="flex flex-wrap items-center gap-1.5">
          <span>
            {expiresOn ? (
              formatIsoDate(expiresOn, '—')
            ) : (
              <span className="text-text-muted">—</span>
            )}
          </span>
          {isExpired ? <Badge variant="danger">Expired</Badge> : null}
          {isNearing ? <Badge variant="warning">Expiring soon</Badge> : null}
        </div>
      </TableCell>
      <TableCell>
        <Badge variant={BATCH_QUALITY_BADGE_VARIANT[balance.quality_status]}>
          {getBatchQualityLabel(balance.quality_status)}
        </Badge>
      </TableCell>
      <TableCell numeric>
        {formatNumericDisplay(balance.on_hand_qty_base)}
      </TableCell>
      <TableCell numeric>
        {formatNumericDisplay(balance.available_qty_base)}
      </TableCell>
      <TableCell numeric>{formatUnitCost(balance.average_unit_cost)}</TableCell>
    </TableRow>
  );
}
