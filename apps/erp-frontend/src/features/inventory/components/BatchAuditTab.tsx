import { useCallback } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Pagination } from '../../../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import { useBatchAuditState } from '../hooks/useBatchAuditState';
import { BatchAuditFilterBar } from './BatchAuditFilterBar';
import { BatchAuditTableRow } from './BatchAuditTableRow';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';

export function BatchAuditTab() {
  const state = useBatchAuditState();
  const handleScan = useCallback(
    (code: string) => {
      state.setSearch(extractBarcodeSearchTerm(code) || code.trim());
    },
    [state]
  );

  useBarcodeScanner({ enabled: state.canRead, onScan: handleScan });

  if (!state.canRead) {
    return (
      <Card>
        <CardHeader title="Batch Audit & Expiry Filter" />
        <div className="p-4">
          <Alert variant="warning" title="Access restricted">
            Batch audit requires inventory read permission.
          </Alert>
        </div>
      </Card>
    );
  }

  return (
    <Card>
      <CardHeader
        title="Batch Expiry & Recall Audit"
        description="Filter by quality status (Available, Quarantined, Expired, Recalled) or upcoming expiry cutoff date."
        action={
          <Badge variant="info">
            All Branches — Expiry &amp; Recall Registry
          </Badge>
        }
      />
      <BatchAuditFilterBar
        search={state.search}
        onSearchChange={state.setSearch}
        status={state.status}
        onStatusChange={state.handleStatusChange}
        expiringBefore={state.expiringBefore}
        onExpiringBeforeChange={state.setExpiringBefore}
        hasFilters={state.hasFilters}
        onClearFilters={state.clearFilters}
      />

      {state.hasLookupError && state.lookupErrorFeedback ? (
        <div className="border-border border-b px-4 py-3">
          <Alert
            variant="warning"
            title={state.lookupErrorFeedback.title}
            supportRef={state.lookupSupportRef}
          >
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>{state.lookupErrorFeedback.message}</span>
              {state.lookupErrorFeedback.isRetryable ? (
                <Button
                  variant="secondary"
                  size="sm"
                  isLoading={state.isRetryingLookups}
                  onClick={state.retryLookups}
                >
                  Retry
                </Button>
              ) : null}
            </div>
          </Alert>
        </div>
      ) : null}

      {state.isLoading ? (
        <InventoryTabLoadingState
          showSkeleton={state.showInitialSkeleton}
          label="Loading batch audit records"
          className="p-4"
        />
      ) : state.isError ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load batches"
            error={state.errorFeedback}
            isRetrying={state.isRetrying}
            onRetry={state.retry}
          />
        </div>
      ) : (
        <UpdatingSurface
          isUpdating={state.isUpdating}
          className="min-h-[260px]"
        >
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
      )}
      {!state.isLoading && !state.isError && state.showPagination ? (
        <Pagination
          className="border-border border-t px-4 py-3"
          {...state.paginationProps}
        />
      ) : null}
    </Card>
  );
}
