import { useCallback } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { Pagination } from '../../../components/ui/Pagination';
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import { useBatchAuditState } from '../hooks/useBatchAuditState';
import { BatchAuditFilterBar } from './BatchAuditFilterBar';
import { BatchAuditTableSection } from './BatchAuditTableSection';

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

      <BatchAuditTableSection state={state} />

      {!state.isLoading && !state.isError && state.showPagination ? (
        <TableCardFooter>
          <Pagination {...state.paginationProps} />
        </TableCardFooter>
      ) : null}
    </Card>
  );
}
