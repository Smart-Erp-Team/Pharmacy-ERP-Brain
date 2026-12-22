import { CheckCircle2 } from 'lucide-react';
import { useState } from 'react';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorAlert } from '../components/ui/ErrorAlert';
import { Pagination } from '../components/ui/Pagination';
import type { SelectOption } from '../components/ui/Select';
import { Skeleton } from '../components/ui/Skeleton';
import {
  errorFeedback,
  formatApiErrorMessage,
} from '../lib/api/errorFormatting';
import { hasNextNumberedPage } from '../lib/api/pagination';
import { useSyncReconciliationsQuery } from '../lib/api/useLocalNode';
import { SyncAdminFiltersBar } from './SyncAdminFiltersBar';
import {
  RECONCILIATION_STATUS_FILTER_OPTIONS,
  isReconciliationStatusFilter,
  type ReconciliationStatusFilter,
} from './syncAdminSchemas';
import { SyncReconciliationRow } from './SyncReconciliationRow';

const PAGE_SIZE = 10;

export interface SyncReconciliationsTabProps {
  branchOptions: readonly SelectOption[];
}

export function SyncReconciliationsTab({
  branchOptions,
}: SyncReconciliationsTabProps) {
  const [branchId, setBranchId] = useState('');
  const [status, setStatus] =
    useState<ReconciliationStatusFilter>('PENDING_REVIEW');
  const [page, setPage] = useState(1);

  const query = useSyncReconciliationsQuery({
    ...(branchId ? { branch_id: branchId } : {}),
    ...(status !== 'ALL' ? { status } : {}),
    page,
    page_size: PAGE_SIZE,
  });

  const items = query.data?.items ?? [];
  const handleRefresh = () => {
    void query.refetch();
  };

  return (
    <div className="flex flex-col gap-4">
      <SyncAdminFiltersBar
        branchId={branchId}
        branchOptions={branchOptions}
        onBranchChange={(value) => {
          setBranchId(value);
          setPage(1);
        }}
        statusValue={status}
        statusOptions={RECONCILIATION_STATUS_FILTER_OPTIONS}
        onStatusChange={(value) => {
          if (isReconciliationStatusFilter(value)) {
            setStatus(value);
            setPage(1);
          }
        }}
        isRefreshing={query.isFetching}
        onRefresh={handleRefresh}
      />

      {query.isError ? (
        <ErrorAlert
          title="Unable to load reconciliations"
          error={errorFeedback(
            query.error,
            formatApiErrorMessage(
              query.error,
              'Could not load reconciliation records.'
            )
          )}
          isRetrying={query.isFetching}
          onRetry={handleRefresh}
        />
      ) : null}

      {query.isPending ? (
        <div className="flex flex-col gap-3">
          <Skeleton className="h-28 w-full" />
          <Skeleton className="h-28 w-full" />
        </div>
      ) : items.length === 0 ? (
        <EmptyState
          icon={<CheckCircle2 className="text-success h-5 w-5" />}
          title={
            status === 'PENDING_REVIEW'
              ? 'No pending reconciliations.'
              : 'No reconciliation records found.'
          }
          description={
            status === 'PENDING_REVIEW'
              ? 'All discarded operations have been reviewed and signed off.'
              : 'No reconciliation items match the selected filters.'
          }
        />
      ) : (
        <div className="flex flex-col gap-3">
          {items.map((item) => (
            <SyncReconciliationRow
              key={item.reconciliation_id}
              item={item}
              onResolved={handleRefresh}
            />
          ))}
          <div className="border-border bg-background/40 rounded-md border px-3.5 py-2.5">
            <Pagination
              page={page}
              pageSize={PAGE_SIZE}
              itemCount={query.data?.total_count}
              hasNextPage={hasNextNumberedPage(query.data)}
              isDisabled={query.isFetching}
              onPageChange={setPage}
            />
          </div>
        </div>
      )}
    </div>
  );
}
