import { CheckCircle2 } from 'lucide-react';
import { Button } from '../components/ui/Button';
import { ClearFiltersButton } from '../components/ui/ClearFiltersButton';
import { EmptyState } from '../components/ui/EmptyState';
import { Pagination } from '../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../components/ui/Table';
import type {
  NormalizedSyncConflictItem,
  SyncConflictStatusFilter,
} from '../types/api';
import { SyncConflictRow } from './SyncConflictRow';

export interface SyncConflictsTableCardProps {
  items: readonly NormalizedSyncConflictItem[];
  page: number;
  pageSize: number;
  totalCount?: number | null;
  hasNextPage: boolean;
  status: SyncConflictStatusFilter;
  hasActiveFilters: boolean;
  selectedOperationId?: string | null;
  isBusy: boolean;
  isFetching: boolean;
  onSelect: (operationId: string) => void;
  onPageChange: (page: number) => void;
  onClearFilters: () => void;
}

export function SyncConflictsTableCard({
  items,
  page,
  pageSize,
  totalCount,
  hasNextPage,
  status,
  hasActiveFilters,
  selectedOperationId,
  isBusy,
  isFetching,
  onSelect,
  onPageChange,
  onClearFilters,
}: SyncConflictsTableCardProps) {
  if (items.length === 0) {
    return (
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
          ) : hasActiveFilters ? (
            <ClearFiltersButton onClick={onClearFilters} />
          ) : undefined
        }
      />
    );
  }

  return (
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
              isSelected={selectedOperationId === item.operation_id}
              onSelect={onSelect}
            />
          ))}
        </TableBody>
      </Table>
      <div className="border-border bg-background/40 border-t px-3.5 py-2.5">
        <Pagination
          page={page}
          pageSize={pageSize}
          itemCount={totalCount}
          hasNextPage={hasNextPage}
          isDisabled={isFetching || isBusy}
          onPageChange={onPageChange}
        />
      </div>
    </div>
  );
}
