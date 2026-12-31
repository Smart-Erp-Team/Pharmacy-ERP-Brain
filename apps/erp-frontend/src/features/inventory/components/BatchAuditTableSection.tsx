import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import type { useBatchAuditState } from '../hooks/useBatchAuditState';
import { BatchAuditTableRow } from './BatchAuditTableRow';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';

export interface BatchAuditTableSectionProps {
  readonly state: ReturnType<typeof useBatchAuditState>;
}

export function BatchAuditTableSection({ state }: BatchAuditTableSectionProps) {
  if (state.isLoading) {
    return (
      <InventoryTabLoadingState
        showSkeleton={state.showInitialSkeleton}
        label="Loading batch audit records"
        className="p-4"
      />
    );
  }

  if (state.isError) {
    return (
      <div className="p-4">
        <ErrorAlert
          title="Could not load batches"
          error={state.errorFeedback}
          isRetrying={state.isRetrying}
          onRetry={state.retry}
        />
      </div>
    );
  }

  return (
    <UpdatingSurface isUpdating={state.isUpdating} className="min-h-[260px]">
      {state.items.length === 0 ? (
        <EmptyState
          title="No matching batches"
          description={
            state.hasFilters
              ? 'Try adjusting or clearing the quality status, expiry date, or search filter.'
              : 'No inventory batches are registered for this organization yet.'
          }
          action={
            state.hasFilters ? (
              <Button variant="secondary" onClick={state.clearFilters}>
                Clear filters
              </Button>
            ) : undefined
          }
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Batch number</TableHead>
              <TableHead>Product</TableHead>
              <TableHead>Manufactured</TableHead>
              <TableHead>Expires</TableHead>
              <TableHead>Quality status</TableHead>
              <TableHead>Last updated</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {state.items.map((batch) => (
              <BatchAuditTableRow
                key={batch.batch_id}
                batch={batch}
                product={state.productById.get(batch.product_id)}
              />
            ))}
          </TableBody>
        </Table>
      )}
    </UpdatingSurface>
  );
}
