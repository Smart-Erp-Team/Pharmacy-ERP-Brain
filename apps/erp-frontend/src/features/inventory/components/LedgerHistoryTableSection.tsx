import { Button } from '../../../components/ui/Button';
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
import { TableCardFooter } from '../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import {
  LEDGER_HEADERS,
  type useLedgerHistoryState,
} from '../hooks/useLedgerHistoryState';
import { InventoryTabLoadingState } from './InventoryTabLoadingState';
import { LedgerTxnTableRow } from './LedgerTxnTableRow';

export interface LedgerHistoryTableSectionProps {
  readonly ledger: ReturnType<typeof useLedgerHistoryState>;
}

export function LedgerHistoryTableSection({
  ledger,
}: LedgerHistoryTableSectionProps) {
  const txnsQuery = ledger.transactionsQuery;

  if (txnsQuery.isError) {
    return (
      <div className="p-5">
        <ErrorAlert
          title="Could not load ledger history"
          error={ledger.listErrorFeedback}
          isRetrying={txnsQuery.isFetching}
          onRetry={ledger.retryList}
        />
      </div>
    );
  }

  if (txnsQuery.isLoading) {
    return (
      <InventoryTabLoadingState
        showSkeleton={ledger.showInitialSkeleton}
        label="Loading ledger history"
        className="p-5"
      />
    );
  }

  return (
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
          <TableCardFooter>
            <Pagination {...ledger.paginationProps} />
          </TableCardFooter>
        </>
      )}
    </UpdatingSurface>
  );
}
