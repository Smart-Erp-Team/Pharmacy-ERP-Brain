import { Badge } from '../../../components/ui/Badge';
import { TableCell, TableRow } from '../../../components/ui/Table';
import {
  getInventoryTxnTypeLabel,
  humanizeEnumCode,
} from '../../../lib/formatters/enumLabels';
import type { InventoryTxn } from '../../../types/api';
import {
  formatLocalTimestamp,
  formatUtcTimestamp,
  getTxnStatusBadgeVariant,
  getTxnTypeBadgeVariant,
} from '../hooks/useLedgerHistoryState';

export interface LedgerTxnTableRowProps {
  txn: InventoryTxn;
  createdByLabel: string;
  onViewDetails: (txn: InventoryTxn) => void;
}

export function LedgerTxnTableRow({
  txn,
  createdByLabel,
  onViewDetails,
}: LedgerTxnTableRowProps) {
  const reasonLabel = txn.reason_code?.trim()
    ? humanizeEnumCode(txn.reason_code)
    : null;

  return (
    <TableRow>
      <TableCell className="font-mono font-semibold">
        <button
          type="button"
          onClick={() => onViewDetails(txn)}
          className="text-primary focus-visible:ring-primary/40 cursor-pointer rounded-sm font-mono font-semibold hover:underline focus-visible:ring-2 focus-visible:outline-none"
        >
          {txn.transaction_no}
        </button>
      </TableCell>
      <TableCell>
        <Badge variant={getTxnTypeBadgeVariant(txn.transaction_type)}>
          {getInventoryTxnTypeLabel(txn.transaction_type)}
        </Badge>
      </TableCell>
      <TableCell>
        <Badge variant={getTxnStatusBadgeVariant(txn.status)} dot>
          {humanizeEnumCode(txn.status)}
        </Badge>
      </TableCell>
      <TableCell
        className="max-w-[200px] truncate"
        title={reasonLabel ?? undefined}
      >
        {reasonLabel ?? <span className="text-text-muted">—</span>}
      </TableCell>
      <TableCell
        className="tabular-nums"
        title={
          txn.posted_at
            ? formatUtcTimestamp(txn.posted_at, '') || undefined
            : undefined
        }
      >
        {txn.posted_at ? (
          formatLocalTimestamp(txn.posted_at)
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell className="max-w-[180px] truncate" title={createdByLabel}>
        {createdByLabel}
      </TableCell>
      <TableCell numeric>{txn.lines.length}</TableCell>
    </TableRow>
  );
}
