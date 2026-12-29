import { CheckCircle2 } from 'lucide-react';
import { Button } from '../components/ui/Button';
import { ClearFiltersButton } from '../components/ui/ClearFiltersButton';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorAlert } from '../components/ui/ErrorAlert';
import { Pagination } from '../components/ui/Pagination';
import type { SelectOption } from '../components/ui/Select';
import { Skeleton } from '../components/ui/Skeleton';
import { UpdatingSurface } from '../components/ui/UpdatingSurface';
import { queryErrorFeedback } from '../lib/api/errorFormatting';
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
  branchId: string;
  onBranchIdChange: (value: string) => void;
  status: ReconciliationStatusFilter;
  onStatusChange: (value: ReconciliationStatusFilter) => void;
  page: number;
  onPageChange: (value: number) => void;
  isBusy?: boolean;
}

export function SyncReconciliationsTab({
  branchOptions,
  branchId,
  onBranchIdChange,
  status,
  onStatusChange,
  page,
  onPageChange,
  isBusy = false,
}: SyncReconciliationsTabProps) {
  const query = useSyncReconciliationsQuery({
    ...(branchId ? { branch_id: branchId } : {}),
    ...(status !== 'ALL' ? { status } : {}),
    page,
    page_size: PAGE_SIZE,
  });
  const items = query.data?.items ?? [];
  const hasActiveFilters = branchId !== '' || status !== 'PENDING_REVIEW';
  const queryError = query.isError
    ? queryErrorFeedback(query.error, {
        fallbackTitle: 'Unable to load reconciliations',
        fallbackMessage: 'Could not load reconciliation records.',
      })
    : null;
  const handleRefresh = () => void query.refetch();

  return (
    <div className="flex flex-col gap-4">
      <SyncAdminFiltersBar
        branchId={branchId}
        branchOptions={branchOptions}
        onBranchChange={(value) => {
          onBranchIdChange(value);
          onPageChange(1);
        }}
        statusValue={status}
        statusOptions={RECONCILIATION_STATUS_FILTER_OPTIONS}
        onStatusChange={(value) => {
          if (isReconciliationStatusFilter(value)) {
            onStatusChange(value);
            onPageChange(1);
          }
        }}
        isRefreshing={query.isFetching}
        disabled={isBusy}
        onRefresh={handleRefresh}
      />
      {queryError ? (
        <ErrorAlert
          title={queryError.title}
          error={queryError}
          isRetrying={query.isFetching}
          onRetry={queryError.isRetryable ? handleRefresh : undefined}
        />
      ) : null}
      {query.isPending && !query.data ? (
        <div className="flex flex-col gap-3">
          <Skeleton className="h-28 w-full" />
          <Skeleton className="h-28 w-full" />
        </div>
      ) : (
        <UpdatingSurface
          isUpdating={query.isFetching && Boolean(query.data)}
          className="min-h-[260px]"
        >
          {items.length === 0 ? (
            <EmptyState
              icon={<CheckCircle2 className="text-success h-5 w-5" />}
              title={
                page > 1
                  ? 'No reconciliations on this page.'
                  : status === 'PENDING_REVIEW'
                    ? 'No pending reconciliations.'
                    : 'No reconciliation records found.'
              }
              description={
                page > 1
                  ? 'The remaining entries may have moved after an update.'
                  : status === 'PENDING_REVIEW'
                    ? 'All discarded operations have been reviewed and signed off.'
                    : 'No reconciliation items match the selected filters.'
              }
              action={
                page > 1 ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    disabled={isBusy}
                    onClick={() => onPageChange(1)}
                  >
                    Back to page 1
                  </Button>
                ) : hasActiveFilters ? (
                  <ClearFiltersButton
                    onClick={() => {
                      onBranchIdChange('');
                      onStatusChange('PENDING_REVIEW');
                      onPageChange(1);
                    }}
                  />
                ) : undefined
              }
            />
          ) : (
            <div className="flex flex-col gap-3">
              {items.map((item) => (
                <SyncReconciliationRow
                  key={item.reconciliation_id}
                  item={item}
                />
              ))}
              <div className="border-border bg-background/40 rounded-md border px-3.5 py-2.5">
                <Pagination
                  page={page}
                  pageSize={PAGE_SIZE}
                  itemCount={query.data?.total_count}
                  hasNextPage={hasNextNumberedPage(query.data)}
                  isDisabled={query.isFetching || isBusy}
                  onPageChange={onPageChange}
                />
              </div>
            </div>
          )}
        </UpdatingSurface>
      )}
    </div>
  );
}
