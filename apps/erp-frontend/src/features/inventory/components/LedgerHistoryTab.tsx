import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import type { InventoryTxn } from '../../../types/api';
import { useLedgerHistoryState } from '../hooks/useLedgerHistoryState';
import { LedgerHistoryFilterBar } from './LedgerHistoryFilterBar';
import { LedgerHistoryTableSection } from './LedgerHistoryTableSection';
import { LedgerTxnDetailModal } from './LedgerTxnDetailModal';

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
          <div className="p-5">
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

  return (
    <Card>
      <CardHeader
        title="Stock Movement Log"
        description="Read-only history of all stock movements for the selected branch."
      />
      <LedgerHistoryFilterBar
        filterSelects={ledger.filterSelects}
        filterDates={ledger.filterDates}
        hasActiveFilters={ledger.hasActiveFilters}
        onClearFilters={ledger.clearFilters}
      />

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

      <LedgerHistoryTableSection ledger={ledger} />
      <LedgerTxnDetailModal {...ledger.detailModalProps} />
    </Card>
  );
}
