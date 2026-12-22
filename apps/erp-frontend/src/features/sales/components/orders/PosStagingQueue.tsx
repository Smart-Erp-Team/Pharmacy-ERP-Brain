import { useAuth } from '../../../../hooks/useAuth';
import { useSalesBusinessDate } from '../../hooks/useSalesBusinessDate';
import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';
import {
  mergeStagedCatalogLines,
  toPickedCatalogLine,
  type PosStagedQueueItem,
  type PosStagingQueueActions,
} from '../../hooks/usePosStagingQueue';
import type { PickedCatalogLineInput } from '../../schemas/salesOrderSchema';
import { PosStagingQueueRow } from './PosStagingQueueRow';

export interface PosStagingQueueProps {
  items: readonly PosStagedQueueItem[];
  branchId?: string;
  currencyCode?: string;
  actions: PosStagingQueueActions;
  onAddLine: (line: PickedCatalogLineInput) => void;
  onAfterCommit?: () => void;
}

export function PosStagingQueue({
  items,
  branchId,
  currencyCode,
  actions,
  onAddLine,
  onAfterCommit,
}: PosStagingQueueProps) {
  const { activeBranchId, branchIds } = useAuth();
  const resolvedBranchId =
    branchId?.trim() || activeBranchId || branchIds[0] || '';
  const businessDate = useSalesBusinessDate(
    resolvedBranchId,
    items.some((item) => item.scanMetadata?.expiresOn)
  );
  if (items.length === 0) {
    return null;
  }

  const committableItems = items.filter(
    (item) => toPickedCatalogLine(item) !== null
  );
  const mergedLines = mergeStagedCatalogLines(committableItems);
  const canAddAll = mergedLines.length > 0;

  const handleAddAll = () => {
    if (!canAddAll) {
      return;
    }
    for (const line of mergedLines) {
      onAddLine(line);
    }
    const committableIds = committableItems.map((item) => item.queueItemId);
    if (committableIds.length === items.length) {
      actions.clearQueue();
    } else {
      actions.removeRows(committableIds);
    }
    onAfterCommit?.();
  };

  const handleCommitRow = (
    queueItemId: string,
    line: PickedCatalogLineInput
  ) => {
    onAddLine(line);
    actions.removeRow(queueItemId);
    onAfterCommit?.();
  };

  return (
    <section
      aria-label="Selected Drugs Queue"
      className="border-border bg-background flex flex-col gap-3 rounded-md border p-3"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <h3 className="text-card-title text-text">Selected Drugs Queue</h3>
          <Badge variant="info">
            {items.length} {items.length === 1 ? 'item' : 'items'}
          </Badge>
        </div>
        <div className="flex items-center gap-2">
          <Button variant="ghost" onClick={actions.clearQueue}>
            Clear
          </Button>
          <Button
            variant="primary"
            disabled={!canAddAll}
            onClick={handleAddAll}
          >
            Add All to Order
          </Button>
        </div>
      </div>

      <ul aria-label="Selected drugs queue" className="flex flex-col gap-2">
        {items.map((item) => (
          <PosStagingQueueRow
            key={item.queueItemId}
            item={item}
            branchId={resolvedBranchId}
            businessDate={businessDate}
            currencyCode={currencyCode}
            actions={actions}
            onCommitRow={handleCommitRow}
          />
        ))}
      </ul>
    </section>
  );
}
