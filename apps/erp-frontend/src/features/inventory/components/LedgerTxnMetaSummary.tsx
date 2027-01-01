import { Badge } from '../../../components/ui/Badge';
import {
  getInventoryTxnTypeLabel,
  humanizeEnumCode,
} from '../../../lib/formatters/enumLabels';
import type { InventoryTxn } from '../../../types/api';
import {
  getTxnStatusBadgeVariant,
  getTxnTypeBadgeVariant,
} from '../hooks/useLedgerHistoryState';

export interface LedgerTxnMetaRow {
  readonly label: string;
  readonly value: string;
  readonly valueClass: string;
  readonly wrapClass?: string;
  readonly title?: string;
}

export interface LedgerTxnMetaSummaryProps {
  readonly txn: InventoryTxn;
  readonly metaRows: readonly LedgerTxnMetaRow[];
}

export function LedgerTxnMetaSummary({
  txn,
  metaRows,
}: LedgerTxnMetaSummaryProps) {
  return (
    <dl className="border-border bg-background/50 grid grid-cols-2 gap-4 rounded-md border p-4">
      <div>
        <dt className="text-micro text-text-muted font-semibold tracking-wider uppercase">
          Type
        </dt>
        <dd className="mt-1.5">
          <Badge variant={getTxnTypeBadgeVariant(txn.transaction_type)}>
            {getInventoryTxnTypeLabel(txn.transaction_type)}
          </Badge>
        </dd>
      </div>
      <div>
        <dt className="text-micro text-text-muted font-semibold tracking-wider uppercase">
          Status
        </dt>
        <dd className="mt-1.5">
          <Badge variant={getTxnStatusBadgeVariant(txn.status)} dot>
            {humanizeEnumCode(txn.status)}
          </Badge>
        </dd>
      </div>
      {metaRows.map((row) => (
        <div key={row.label} className={row.wrapClass}>
          <dt className="text-micro text-text-muted font-semibold tracking-wider uppercase">
            {row.label}
          </dt>
          <dd className={`${row.valueClass} tabular-nums`} title={row.title}>
            {row.value}
          </dd>
        </div>
      ))}
    </dl>
  );
}
