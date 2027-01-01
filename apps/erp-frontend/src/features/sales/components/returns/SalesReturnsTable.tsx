import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import type { NormalizedSalesReturnSummary } from '../../../../types/api';
import { SalesReturnTableRow } from './SalesReturnTableRow';

const SKELETON_ROWS = [0, 1, 2, 3, 4] as const;

export interface SalesReturnsTableProps {
  items: readonly NormalizedSalesReturnSummary[];
  branchLabelsById: ReadonlyMap<string, string>;
  isPending: boolean;
  showSkeleton?: boolean;
  isUpdating?: boolean;
  errorMessage: string | null;
  errorTitle?: string;
  isRetryable?: boolean;
  supportRef?: string;
  hasActiveFilters: boolean;
  canSettleRefund?: boolean;
  isBranchLocal?: boolean;
  enrolledBranchId?: string | null;
  onSettleRefund?: (item: NormalizedSalesReturnSummary) => void;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
  onRetry: () => void;
  onClearFilters: () => void;
}

export function SalesReturnsTable(props: SalesReturnsTableProps) {
  const { items, branchLabelsById, isPending, showSkeleton = true } = props;
  const { isUpdating = false, errorMessage, hasActiveFilters } = props;
  const { canSettleRefund = false, isBranchLocal = false } = props;

  if (isPending) {
    return showSkeleton ? (
      <div
        role="status"
        aria-busy="true"
        aria-label="Loading sales returns"
        className="flex flex-col gap-2.5 p-4"
      >
        {SKELETON_ROWS.map((row) => (
          <Skeleton key={row} className="h-9 w-full" />
        ))}
      </div>
    ) : (
      <div aria-busy="true" className="min-h-40" />
    );
  }

  if (errorMessage) {
    return (
      <div className="p-4">
        <ErrorAlert
          title={props.errorTitle ?? 'Could not load sales returns'}
          error={{
            title: props.errorTitle,
            message: errorMessage,
            supportRef: props.supportRef,
            isRetryable: props.isRetryable,
          }}
          onRetry={props.isRetryable === false ? undefined : props.onRetry}
        />
      </div>
    );
  }

  const showActions =
    canSettleRefund &&
    items.some(
      (item) =>
        item.status === 'POSTED' && item.refund_status === 'NOT_REFUNDED'
    );

  return (
    <UpdatingSurface isUpdating={isUpdating}>
      {items.length === 0 ? (
        <EmptyState
          title={
            hasActiveFilters
              ? 'No sales returns match your filters'
              : 'No sales returns recorded yet'
          }
          description={
            hasActiveFilters
              ? 'Try clearing or adjusting the branch, invoice, or date filters.'
              : 'Posted sales returns for your authorized branch scope will appear here.'
          }
          action={
            hasActiveFilters ? (
              <Button variant="secondary" onClick={props.onClearFilters}>
                Clear filters
              </Button>
            ) : undefined
          }
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Return No</TableHead>
              <TableHead>Invoice</TableHead>
              <TableHead>Received At</TableHead>
              <TableHead>Branch</TableHead>
              <TableHead>Reason</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Refund Status</TableHead>
              <TableHead numeric>Refund Amount</TableHead>
              {showActions ? <TableHead alignRight>Actions</TableHead> : null}
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((item) => (
              <SalesReturnTableRow
                key={item.return_id}
                item={item}
                branchLabel={branchLabelsById.get(item.branch_id)}
                showActions={showActions}
                canSettleRefund={canSettleRefund}
                isBranchLocal={isBranchLocal}
                enrolledBranchId={props.enrolledBranchId ?? null}
                onSettleRefund={props.onSettleRefund}
                buildReturnDetailPath={props.buildReturnDetailPath}
                buildInvoiceDetailPath={props.buildInvoiceDetailPath}
              />
            ))}
          </TableBody>
        </Table>
      )}
    </UpdatingSurface>
  );
}
