import { ErrorAlert } from '../components/ui/ErrorAlert';
import type { SelectOption } from '../components/ui/Select';
import { Skeleton } from '../components/ui/Skeleton';
import { UpdatingSurface } from '../components/ui/UpdatingSurface';
import { queryErrorFeedback } from '../lib/api/errorFormatting';
import { hasNextNumberedPage } from '../lib/api/pagination';
import { useSyncConflictsQuery } from '../lib/api/useLocalNode';
import type {
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  SyncConflictStatusFilter,
  SyncOperationResultDto,
} from '../types/api';
import { SyncAdminFiltersBar } from './SyncAdminFiltersBar';
import {
  CONFLICT_STATUS_FILTER_OPTIONS,
  isConflictStatusFilter,
} from './syncAdminSchemas';
import {
  SyncConflictActionPanel,
  type SyncConflictActionMode,
} from './SyncConflictActionPanel';
import { SyncConflictOutcomeAlerts } from './SyncConflictOutcomeAlerts';
import { SyncConflictsTableCard } from './SyncConflictsTableCard';

const PAGE_SIZE = 10;

export interface SyncConflictsTabProps {
  branchOptions: readonly SelectOption[];
  branchId: string;
  onBranchIdChange: (value: string) => void;
  status: SyncConflictStatusFilter;
  onStatusChange: (value: SyncConflictStatusFilter) => void;
  page: number;
  onPageChange: (value: number) => void;
  selectedId: string | null;
  onSelectedIdChange: (value: string | null) => void;
  actionMode: SyncConflictActionMode;
  onActionModeChange: (value: SyncConflictActionMode) => void;
  lastRetry: SyncOperationResultDto | null;
  onLastRetryChange: (value: SyncOperationResultDto | null) => void;
  lastPark: NormalizedSyncParkOperationResponse | null;
  onLastParkChange: (value: NormalizedSyncParkOperationResponse | null) => void;
  lastDiscard: NormalizedSyncDiscardOperationResponse | null;
  onLastDiscardChange: (
    value: NormalizedSyncDiscardOperationResponse | null
  ) => void;
  isBusy?: boolean;
  onOpenReconciliations: () => void;
}

export function SyncConflictsTab(props: SyncConflictsTabProps) {
  const { branchId, status, page, selectedId, isBusy = false } = props;
  const query = useSyncConflictsQuery({
    ...(branchId ? { branch_id: branchId } : {}),
    status,
    page,
    page_size: PAGE_SIZE,
  });
  const items = query.data?.items ?? [];
  const selectedConflict =
    items.find((item) => item.operation_id === selectedId) ??
    items.find((item) => item.is_head_of_line) ??
    items[0] ??
    null;
  const queryError = query.isError
    ? queryErrorFeedback(query.error, {
        fallbackTitle: 'Unable to load sync conflicts',
        fallbackMessage: 'Could not load branch sync conflicts.',
      })
    : null;
  const clearFeedback = () => {
    props.onLastRetryChange(null);
    props.onLastParkChange(null);
    props.onLastDiscardChange(null);
  };
  const resetSelection = () => {
    props.onSelectedIdChange(null);
    clearFeedback();
  };

  return (
    <div className="flex flex-col gap-4">
      <SyncAdminFiltersBar
        branchId={branchId}
        branchOptions={props.branchOptions}
        onBranchChange={(value) => {
          props.onBranchIdChange(value);
          props.onPageChange(1);
          resetSelection();
        }}
        statusValue={status}
        statusOptions={CONFLICT_STATUS_FILTER_OPTIONS}
        onStatusChange={(value) => {
          if (isConflictStatusFilter(value)) {
            props.onStatusChange(value);
            props.onPageChange(1);
            resetSelection();
          }
        }}
        isRefreshing={query.isFetching}
        disabled={isBusy}
        onRefresh={() => void query.refetch()}
      />
      {queryError ? (
        <ErrorAlert
          title={queryError.title}
          error={queryError}
          isRetrying={query.isFetching}
          onRetry={
            queryError.isRetryable ? () => void query.refetch() : undefined
          }
        />
      ) : null}
      {query.isPending && !query.data ? (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-12 w-full" />
          <Skeleton className="h-12 w-full" />
        </div>
      ) : (
        <UpdatingSurface
          isUpdating={query.isFetching && Boolean(query.data)}
          className="min-h-[260px]"
        >
          <SyncConflictsTableCard
            items={items}
            page={page}
            pageSize={PAGE_SIZE}
            totalCount={query.data?.total_count}
            hasNextPage={hasNextNumberedPage(query.data)}
            status={status}
            hasActiveFilters={branchId !== '' || status !== 'CONFLICT'}
            selectedOperationId={selectedConflict?.operation_id}
            isBusy={isBusy}
            isFetching={query.isFetching}
            onSelect={(id) => {
              props.onSelectedIdChange(id);
              props.onActionModeChange('retry');
              clearFeedback();
            }}
            onPageChange={(nextPage) => {
              props.onPageChange(nextPage);
              props.onSelectedIdChange(null);
            }}
            onClearFilters={() => {
              props.onBranchIdChange('');
              props.onStatusChange('CONFLICT');
              props.onPageChange(1);
              resetSelection();
            }}
          />
        </UpdatingSurface>
      )}
      <SyncConflictOutcomeAlerts
        lastRetry={props.lastRetry}
        lastPark={props.lastPark}
        lastDiscard={props.lastDiscard}
        onOpenReconciliations={props.onOpenReconciliations}
      />
      {selectedConflict ? (
        <SyncConflictActionPanel
          conflict={selectedConflict}
          actionMode={props.actionMode}
          disabled={isBusy}
          onActionModeChange={(mode) => {
            props.onActionModeChange(mode);
            clearFeedback();
          }}
          onRetried={(outcome) => {
            props.onLastParkChange(null);
            props.onLastDiscardChange(null);
            props.onLastRetryChange(outcome);
          }}
          onParked={(outcome) => {
            props.onLastRetryChange(null);
            props.onLastDiscardChange(null);
            props.onLastParkChange(outcome);
          }}
          onDiscarded={(outcome) => {
            props.onLastRetryChange(null);
            props.onLastParkChange(null);
            props.onLastDiscardChange(outcome);
          }}
        />
      ) : null}
    </div>
  );
}
