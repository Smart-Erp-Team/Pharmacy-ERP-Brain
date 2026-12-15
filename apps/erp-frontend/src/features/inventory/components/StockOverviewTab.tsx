import { useSearchParams } from 'react-router-dom';
import { Pagination } from '../../../components/ui/Pagination';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { useStockOverviewData } from '../hooks/useInventoryBranchState';
import { formatNumericDisplay } from '../schemas/inventoryAdjustmentSchema';
import { StockOverviewKpiCards } from './StockOverviewKpiCards';

export interface StockOverviewTabProps {
  branchId: string;
  branchName: string;
  onViewBalances?: () => void;
}

export function StockOverviewTab({
  branchId,
  branchName,
  onViewBalances,
}: StockOverviewTabProps) {
  const [params, setParams] = useSearchParams();
  const data = useStockOverviewData(branchId);
  const legacyTitle = import.meta.env.DEV
    ? 'Stage 1 inventory'
    : 'Branch alerts unavailable';

  return (
    <div className="flex flex-col gap-4">
      <StockOverviewKpiCards
        {...data.kpis}
        onViewStatus={(status) => {
          const next = new URLSearchParams(params);
          next.set('stock_status', status);
          setParams(next);
          onViewBalances?.();
        }}
      />
      {data.pagination && (
        <Alert variant="info" title="Partial balance view">
          Product and unit subtotals and held or expired lots cover only this
          page. Use the page controls to review other locations and lots.
        </Alert>
      )}
      {data.pagination && <Pagination {...data.pagination} />}
      {data.kpis.legacy && (
        <Alert variant="info" title={legacyTitle}>
          Showing dated and held stock on this page using the device date.{' '}
          {import.meta.env.DEV
            ? 'Branch alert totals require Stage 2.'
            : 'This server does not provide branch alert totals.'}
        </Alert>
      )}
      <Alert variant="ai" title="Brain Telemetry — Unavailable">
        30-day demand forecast: <strong>Unavailable</strong>. Stockout risk
        score: <strong>Unavailable</strong>. Predictive analytics will appear
        once the Brain telemetry service is connected.
      </Alert>

      <Card>
        <CardHeader
          title="Attention & Flagged Stock"
          description={`${branchName} · Held stock on this page.${data.kpis.legacy ? '' : ' Up to ' + data.previewLimit + ' rows per expiry filter across the branch. Rows may have zero stock or share a lot.'}`}
        />
        <div className="p-4">
          {data.isPreviewLoading ? (
            <div className="flex flex-col gap-2">
              <Skeleton className="h-9 w-full" />
              <Skeleton className="h-9 w-full" />
            </div>
          ) : data.hasPreviewError ? (
            <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
              <Alert variant="danger" title="Could not load inventory overview">
                Some branch counts or alerts could not be retrieved.
              </Alert>
              <Button variant="secondary" onClick={data.retry}>
                Retry
              </Button>
            </div>
          ) : data.flaggedRows.length === 0 ? (
            <EmptyState
              title="No flags in this view"
              description="No held or expiry alerts were found in the displayed records."
            />
          ) : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Product</TableHead>
                  <TableHead>Batch</TableHead>
                  <TableHead>Location</TableHead>
                  <TableHead>Expiry</TableHead>
                  <TableHead>Flag</TableHead>
                  <TableHead numeric>On-hand</TableHead>
                  <TableHead numeric>Available</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {data.flaggedRows.map(({ balance, reason }) => (
                  <TableRow
                    key={`${balance.product_id}-${balance.location_id}-${balance.batch_id}`}
                  >
                    <TableCell className="font-medium">
                      {balance.product_name}
                    </TableCell>
                    <TableCell className="font-mono">
                      {balance.batch_number}
                    </TableCell>
                    <TableCell className="font-mono">
                      {balance.location_code}
                    </TableCell>
                    <TableCell>{balance.expires_on ?? 'Unavailable'}</TableCell>
                    <TableCell>
                      <Badge
                        variant={
                          reason.startsWith('Expiring soon')
                            ? 'warning'
                            : 'danger'
                        }
                      >
                        {reason}
                      </Badge>
                    </TableCell>
                    <TableCell numeric>
                      {formatNumericDisplay(balance.on_hand_qty_base)}
                    </TableCell>
                    <TableCell numeric>
                      {formatNumericDisplay(balance.available_qty_base)}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </div>
      </Card>
    </div>
  );
}
