import { CheckCircle2 } from 'lucide-react';
import { useState } from 'react';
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
import {
  errorFeedback,
  formatApiErrorMessage,
} from '../lib/api/errorFormatting';
import { hasNextNumberedPage } from '../lib/api/pagination';
import { useSyncConflictsQuery } from '../lib/api/useLocalNode';
import type {
  NormalizedSyncDiscardOperationResponse,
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

const PAGE_SIZE = 10;

export interface SyncConflictsTabProps {
  branchOptions: readonly SelectOption[];
  onOpenReconciliations: () => void;
}

export function SyncConflictsTab({
  branchOptions,
  onOpenReconciliations,
}: SyncConflictsTabProps) {
  const [branchId, setBranchId] = useState('');
  const [status, setStatus] = useState<SyncConflictStatusFilter>('CONFLICT');
  const [page, setPage] = useState(1);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [actionMode, setActionMode] = useState<SyncConflictActionMode>('retry');
  const [lastRetry, setLastRetry] = useState<SyncOperationResultDto | null>(
    null
  );
  const [lastDiscard, setLastDiscard] =
    useState<NormalizedSyncDiscardOperationResponse | null>(null);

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

  const clearFeedback = () => {
    setLastRetry(null);
    setLastDiscard(null);
  };
  const resetSelection = () => {
    setSelectedId(null);
    clearFeedback();
  };

  return (
    <div className="flex flex-col gap-4">
      <SyncAdminFiltersBar
        branchId={branchId}
        branchOptions={branchOptions}
        onBranchChange={(value) => {
          setBranchId(value);
          setPage(1);
          resetSelection();
        }}
        statusValue={status}
        statusOptions={CONFLICT_STATUS_FILTER_OPTIONS}
        onStatusChange={(value) => {
          if (isConflictStatusFilter(value)) {
            setStatus(value);
            setPage(1);
            resetSelection();
          }
        }}
        isRefreshing={query.isFetching}
        onRefresh={() => void query.refetch()}
      />
      {lastRetry ? <RetrySyncOutcomeAlert result={lastRetry} /> : null}
      {lastDiscard ? (
        <SyncDiscardOutcomeAlert
          outcome={lastDiscard}
          onOpenReconciliations={onOpenReconciliations}
        />
      ) : null}
      {query.isError ? (
        <ErrorAlert
          title="Unable to load sync conflicts"
          error={errorFeedback(
            query.error,
            formatApiErrorMessage(
              query.error,
              'Could not load branch sync conflicts.'
            )
          )}
          isRetrying={query.isFetching}
          onRetry={() => void query.refetch()}
        />
      ) : null}
      {query.isPending ? (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-12 w-full" />
          <Skeleton className="h-12 w-full" />
        </div>
      ) : items.length === 0 ? (
        <EmptyState
          icon={<CheckCircle2 className="text-success h-5 w-5" />}
          title="All branch queues are clear — no conflicted operations."
          description={
            status === 'CONFLICT'
              ? 'Offline branch transactions are syncing normally.'
              : 'No operations match the selected filters.'
          }
        />
      ) : (
        <div className="border-border overflow-hidden rounded-md border">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Branch &amp; Sequence</TableHead>
                <TableHead>Operation &amp; Summary</TableHead>
                <TableHead>Status &amp; Error</TableHead>
                <TableHead alignRight>Selection</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {items.map((item) => (
                <SyncConflictRow
                  key={item.operation_id}
                  item={item}
                  isSelected={
                    selectedConflict?.operation_id === item.operation_id
                  }
                  onSelect={(id) => {
                    setSelectedId(id);
                    setActionMode('retry');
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
              isDisabled={query.isFetching}
              onPageChange={(nextPage) => {
                setPage(nextPage);
                setSelectedId(null);
              }}
            />
          </div>
        </div>
      )}
      {selectedConflict ? (
        <SyncConflictActionPanel
          conflict={selectedConflict}
          actionMode={actionMode}
          onActionModeChange={(mode) => {
            setActionMode(mode);
            clearFeedback();
          }}
          onRetried={(outcome) => {
            setLastDiscard(null);
            setLastRetry(outcome);
            void query.refetch();
          }}
          onDiscarded={(outcome) => {
            setLastRetry(null);
            setLastDiscard(outcome);
            void query.refetch();
          }}
        />
      ) : null}
    </div>
  );
}
