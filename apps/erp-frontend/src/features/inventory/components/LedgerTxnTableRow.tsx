import { Eye } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import {
  getInventoryTxnTypeLabel,
  humanizeEnumCode,
} from '../../../lib/formatters/enumLabels';
import type { InventoryTxn } from '../../../types/api';
import {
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
  return (
    <TableRow>
      <TableCell className="font-mono font-semibold">
        <button
          type="button"
          onClick={() => onViewDetails(txn)}
          className="text-primary cursor-pointer font-mono font-semibold hover:underline"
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
      <TableCell>
        {txn.reason_code?.trim() ? (
          humanizeEnumCode(txn.reason_code)
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell>
        {txn.posted_at ? (
          formatUtcTimestamp(txn.posted_at)
        ) : (
          <span className="text-text-muted">—</span>
        )}
      </TableCell>
      <TableCell>{createdByLabel}</TableCell>
      <TableCell numeric>{txn.lines.length}</TableCell>
      <TableCell>
        <div className="flex items-center justify-end gap-1 whitespace-nowrap">
          <Button
            variant="ghost"
            size="xs"
            leadingIcon={<Eye className="h-3.5 w-3.5" aria-hidden="true" />}
            onClick={() => onViewDetails(txn)}
          >
            View details
          </Button>
        </div>
      </TableCell>
    </TableRow>
  );
}
