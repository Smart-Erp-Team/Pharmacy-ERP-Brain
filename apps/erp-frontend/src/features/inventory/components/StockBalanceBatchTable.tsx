import { useMemo } from 'react';
import { Loader } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import {
  sortBalancesFefo,
  useBalanceProductDetails,
  type GroupedBalanceItem,
} from '../hooks/useInventoryBranchState';
import { StockBalanceBatchRow } from './StockBalanceBatchRow';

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
      {loading ? (
        <div
          role="status"
          className="text-caption text-text-muted mb-2 inline-flex items-center gap-1.5"
        >
          <Loader className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
          <span>Checking expiry dates…</span>
        </div>
      ) : null}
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
            {sorted.map((item) => (
              <StockBalanceBatchRow
                key={`${item.balance.location_id}-${item.balance.batch_id}`}
                item={item}
                today={today}
                cutoff={cutoff}
              />
            ))}
          </TableBody>
        </Table>
      </div>
    </>
  );
}
