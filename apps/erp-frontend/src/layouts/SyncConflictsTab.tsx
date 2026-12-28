import { CheckCircle2 } from 'lucide-react';
import { Button } from '../components/ui/Button';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorAlert } from '../components/ui/ErrorAlert';
import { Pagination } from '../components/ui/Pagination';
import type { SelectOption } from '../components/ui/Select';
import { Skeleton } from '../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../components/ui/Table';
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
import { RetrySyncOutcomeAlert } from './RetrySyncOutcomeAlert';
import { SyncAdminFiltersBar } from './SyncAdminFiltersBar';
import {
  CONFLICT_STATUS_FILTER_OPTIONS,
  isConflictStatusFilter,
} from './syncAdminSchemas';
import {
  SyncConflictActionPanel,
  type SyncConflictActionMode,
} from './SyncConflictActionPanel';
import { SyncConflictRow } from './SyncConflictRow';
import { SyncDiscardOutcomeAlert } from './SyncDiscardOutcomeAlert';
import { SyncParkOutcomeAlert } from './SyncParkOutcomeAlert';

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

export function SyncConflictsTab({
  branchOptions,
  branchId,
  onBranchIdChange,
  status,
  onStatusChange,
  page,
  onPageChange,
  selectedId,
  onSelectedIdChange,
  actionMode,
  onActionModeChange,
  lastRetry,
  onLastRetryChange,
  lastPark,
  onLastParkChange,
  lastDiscard,
  onLastDiscardChange,
  isBusy = false,
  onOpenReconciliations,
}: SyncConflictsTabProps) {
  const query = useSyncConflictsQuery({
    ...(branchId ? { branch_id: branchId } : {}),
    status,
    page,
    page_size: PAGE_SIZE,
  });
  const items = query.data?.items ?? [];
  const isInitialLoading = query.isPending && !query.data;
  const isUpdating = query.isFetching && Boolean(query.data);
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
    onLastRetryChange(null);
    onLastParkChange(null);
    onLastDiscardChange(null);
  };
  const resetSelection = () => {
    onSelectedIdChange(null);
    clearFeedback();
  };

  return (
    <div className="flex flex-col gap-4">
      <SyncAdminFiltersBar
        branchId={branchId}
        branchOptions={branchOptions}
        onBranchChange={(value) => {
          onBranchIdChange(value);
          onPageChange(1);
          resetSelection();
        }}
        statusValue={status}
        statusOptions={CONFLICT_STATUS_FILTER_OPTIONS}
        onStatusChange={(value) => {
          if (isConflictStatusFilter(value)) {
            onStatusChange(value);
            onPageChange(1);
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
      {isInitialLoading ? (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-12 w-full" />
          <Skeleton className="h-12 w-full" />
        </div>
      ) : (
        <UpdatingSurface isUpdating={isUpdating} className="min-h-[260px]">
          {items.length === 0 ? (
            <EmptyState
              icon={<CheckCircle2 className="text-success h-5 w-5" />}
              title={
                page > 1
                  ? 'No operations on this page.'
                  : 'Everything is synced — no blocked updates.'
              }
              description={
                page > 1
                  ? 'The remaining entries may have moved after an update.'
                  : status === 'CONFLICT'
                    ? 'Offline branch transactions are syncing normally.'
                    : 'No operations match the selected filters.'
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
                ) : undefined
              }
            />
          ) : (
            <div className="border-border overflow-x-auto rounded-md border">
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Branch &amp; Order</TableHead>
                    <TableHead>Action &amp; Summary</TableHead>
                    <TableHead>Status &amp; Error</TableHead>
                    <TableHead alignRight>Selection</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {items.map((item) => (
                    <SyncConflictRow
                      key={item.operation_id}
                      item={item}
                      disabled={isBusy}
                      isSelected={
                        selectedConflict?.operation_id === item.operation_id
                      }
                      onSelect={(id) => {
                        onSelectedIdChange(id);
                        onActionModeChange('retry');
                        clearFeedback();
                      }}
                    />
                  ))}
                </TableBody>
              </Table>
              <div className="border-border bg-background/40 border-t px-3.5 py-2.5">
                <Pagination
                  page={page}
                  pageSize={PAGE_SIZE}
                  itemCount={query.data?.total_count}
                  hasNextPage={hasNextNumberedPage(query.data)}
                  isDisabled={query.isFetching || isBusy}
                  onPageChange={(nextPage) => {
                    onPageChange(nextPage);
                    onSelectedIdChange(null);
                  }}
                />
              </div>
            </div>
          )}
        </UpdatingSurface>
      )}
      {lastRetry ? <RetrySyncOutcomeAlert result={lastRetry} /> : null}
      {lastPark ? <SyncParkOutcomeAlert outcome={lastPark} /> : null}
      {lastDiscard ? (
        <SyncDiscardOutcomeAlert
          outcome={lastDiscard}
          onOpenReconciliations={onOpenReconciliations}
        />
      ) : null}
      {selectedConflict ? (
        <SyncConflictActionPanel
          conflict={selectedConflict}
          actionMode={actionMode}
          disabled={isBusy}
          onActionModeChange={(mode) => {
            onActionModeChange(mode);
            clearFeedback();
          }}
          onRetried={(outcome) => {
            onLastParkChange(null);
            onLastDiscardChange(null);
            onLastRetryChange(outcome);
          }}
          onParked={(outcome) => {
            onLastRetryChange(null);
            onLastDiscardChange(null);
            onLastParkChange(outcome);
          }}
          onDiscarded={(outcome) => {
            onLastRetryChange(null);
            onLastParkChange(null);
            onLastDiscardChange(outcome);
          }}
        />
      ) : null}
    </div>
  );
}
