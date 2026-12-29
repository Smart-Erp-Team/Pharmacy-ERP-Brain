import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Input } from '../../../components/ui/Input';
import { Pagination } from '../../../components/ui/Pagination';
import { Select } from '../../../components/ui/Select';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import type { InventoryTxn } from '../../../types/api';
import {
  LEDGER_HEADERS,
  useLedgerHistoryState,
} from '../hooks/useLedgerHistoryState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { LedgerTxnDetailModal } from './LedgerTxnDetailModal';
import { LedgerTxnTableRow } from './LedgerTxnTableRow';

export interface LedgerHistoryTabProps {
  branchId: string;
  onRequestReversal?: (txn: InventoryTxn) => void;
}

export function LedgerHistoryTab({
  branchId,
  onRequestReversal,
}: LedgerHistoryTabProps) {
  const ledger = useLedgerHistoryState({ branchId, onRequestReversal });

  if (!ledger.canReadLedger || !branchId.trim()) {
    return (
      <Card>
        <CardHeader title="Inventory Ledger History" />
        {!ledger.canReadLedger ? (
          <div className="p-4">
            <Alert variant="warning" title="Access restricted">
              Inventory ledger history is available to Admin and Pharmacist
              roles with inventory read access only.
            </Alert>
          </div>
        ) : (
          <EmptyState
            title="Select a branch"
            description="Choose an active branch to view its inventory ledger history."
          />
        )}
      </Card>
    );
  }

  const txnsQuery = ledger.transactionsQuery;

  return (
    <Card>
      <CardHeader
        title="Stock Movement Log"
        description="Read-only history of all stock movements for the selected branch."
      />
      <div className="border-border bg-background/40 flex flex-wrap items-end gap-3 border-b px-5 py-3.5">
        {ledger.filterSelects.map((f) => (
          <div key={f.label} className="min-w-[180px] flex-1">
            <Select {...f} />
          </div>
        ))}
        {ledger.filterDates.map((f) => (
          <div key={f.label} className="min-w-[160px]">
            <Input type="date" {...f} />
          </div>
        ))}
        {ledger.hasActiveFilters ? (
          <ClearFiltersButton onClick={ledger.clearFilters} />
        ) : null}
      </div>

      {ledger.hasLookupError ? (
        <div className="border-border border-b px-4 py-3">
          <Alert
            variant="warning"
            supportRef={ledger.lookupSupportRef}
            title={
              ledger.lookupErrorFeedback?.title ??
              'Some lookup labels are unavailable'
            }
          >
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>{ledger.lookupErrorMessage}</span>
              {ledger.lookupErrorFeedback?.isRetryable !== false ? (
                <Button
                  variant="secondary"
                  size="sm"
                  isLoading={ledger.isRetryingLookups}
                  onClick={ledger.retryLookups}
                >
                  Retry lookups
                </Button>
              ) : null}
            </div>
          </Alert>
        </div>
      ) : null}

      {txnsQuery.isError ? (
        <div className="p-4">
          <ErrorAlert
            title="Could not load ledger history"
            error={ledger.listErrorFeedback}
            isRetrying={txnsQuery.isFetching}
            onRetry={ledger.retryList}
          />
        </div>
      ) : txnsQuery.isLoading ? (
        <InventoryTabLoadingState
          showSkeleton={ledger.showInitialSkeleton}
          label="Loading ledger history"
          className="p-4"
        />
      ) : (
        <UpdatingSurface isUpdating={ledger.isUpdating}>
          {ledger.tableRows.length === 0 ? (
            <EmptyState
              title={ledger.emptyTitle}
              description={ledger.emptyDescription}
              action={
                ledger.hasActiveFilters ? (
                  <Button variant="secondary" onClick={ledger.clearFilters}>
                    Clear filters
                  </Button>
                ) : undefined
              }
            />
          ) : (
            <>
              <Table>
                <TableHeader>
                  <TableRow>
                    {LEDGER_HEADERS.map((h) => (
                      <TableHead key={h}>{h}</TableHead>
                    ))}
                    <TableHead numeric>Lines</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {ledger.tableRows.map(({ txn, createdByLabel }) => (
                    <LedgerTxnTableRow
                      key={txn.inventory_txn_id}
                      txn={txn}
                      createdByLabel={createdByLabel}
                      onViewDetails={ledger.openDetailModal}
                    />
                  ))}
                </TableBody>
              </Table>
              <Pagination
                className="border-border border-t px-4 py-3"
                {...ledger.paginationProps}
              />
            </>
          )}
        </UpdatingSurface>
      )}
      <LedgerTxnDetailModal {...ledger.detailModalProps} />
    </Card>
  );
}
