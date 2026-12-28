import { useMemo } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Badge } from '../../../components/ui/Badge';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import {
  getBatchQualityLabel,
  getLocationTypeLabel,
} from '../../../lib/formatters/enumLabels';
import {
  BATCH_QUALITY_BADGE_VARIANT,
  isBalanceExpired,
  isNonLotBatchNumber,
  useBalanceProductDetails,
  LOCATION_TYPE_BADGE_VARIANT,
  sortBalancesFefo,
  type GroupedBalanceItem,
} from '../hooks/useInventoryBranchState';
import {
  formatUnitCost,
  formatNumericDisplay,
} from '../schemas/inventoryAdjustmentSchema';

export type StockBalanceBatchItem = GroupedBalanceItem;

export interface StockBalanceBatchTableProps {
  items: readonly StockBalanceBatchItem[];
  productId: string;
  branchId: string;
}

export function StockBalanceBatchTable({
  items,
  productId,
  branchId,
}: StockBalanceBatchTableProps) {
  const details = useBalanceProductDetails(items, productId, branchId);
  const { today, cutoff, error, errorFeedback, retry, loading } = details;
  const sorted = useMemo(() => sortBalancesFefo(items), [items]);

  return (
    <>
      {error && errorFeedback ? (
        <div className="mb-2">
          <Alert
            variant="warning"
            title={errorFeedback.title}
            supportRef={errorFeedback.supportRef}
          >
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>{errorFeedback.message}</span>
              {errorFeedback.isRetryable ? (
                <Button variant="secondary" size="sm" onClick={retry}>
                  {error}
                </Button>
              ) : null}
            </div>
          </Alert>
        </div>
      ) : null}
      {loading && <span role="status">Checking expiry dates…</span>}
      <div className="border-border overflow-hidden rounded-sm border">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Location</TableHead>
              <TableHead>Batch</TableHead>
              <TableHead>Manufactured</TableHead>
              <TableHead>Expiry</TableHead>
              <TableHead>Quality</TableHead>
              <TableHead numeric>On-hand</TableHead>
              <TableHead numeric>Available</TableHead>
              <TableHead numeric>Avg cost</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {sorted.map(({ balance, location }) => {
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
              const rowClass =
                `${rowColor} ${isDepleted ? 'opacity-70' : ''}`.trim();
              return (
                <TableRow
                  key={`${balance.location_id}-${balance.batch_id}`}
                  className={rowClass}
                >
                  <TableCell>
                    <div className="flex flex-wrap items-center gap-1.5">
                      <span className="font-medium">
                        {location?.name ?? balance.location_code}
                      </span>
                      <span className="text-caption text-text-muted font-mono">
                        {balance.location_code}
                      </span>
                      <Badge
                        variant={
                          LOCATION_TYPE_BADGE_VARIANT[balance.location_type]
                        }
                      >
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
                  <TableCell>
                    {balance.manufactured_on ?? (
                      <span className="text-text-muted">—</span>
                    )}
                  </TableCell>
                  <TableCell>
                    <div className="flex flex-wrap items-center gap-1.5">
                      <span>
                        {expiresOn ?? (
                          <span className="text-text-muted">—</span>
                        )}
                      </span>
                      {isExpired ? (
                        <Badge variant="danger">Expired</Badge>
                      ) : null}
                      {isNearing ? (
                        <Badge variant="warning">Expiring soon</Badge>
                      ) : null}
                    </div>
                  </TableCell>
                  <TableCell>
                    <Badge
                      variant={
                        BATCH_QUALITY_BADGE_VARIANT[balance.quality_status]
                      }
                    >
                      {getBatchQualityLabel(balance.quality_status)}
                    </Badge>
                  </TableCell>
                  <TableCell numeric>
                    {formatNumericDisplay(balance.on_hand_qty_base)}
                  </TableCell>
                  <TableCell numeric>
                    {formatNumericDisplay(balance.available_qty_base)}
                  </TableCell>
                  <TableCell numeric>
                    {formatUnitCost(balance.average_unit_cost)}
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      </div>
    </>
  );
}
