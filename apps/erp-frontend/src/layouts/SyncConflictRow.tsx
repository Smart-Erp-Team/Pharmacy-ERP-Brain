import { Badge } from '../components/ui/Badge';
import { TableCell, TableRow } from '../components/ui/Table';
import { formatUtcTimestamp } from '../lib/dateUtils';
import {
  formatBranchLabel,
  formatCurrencyAmount,
  formatQuantity,
} from '../lib/formatCurrencyAmount';
import { getEnumLabelMeta } from '../lib/formatters/enumLabels';
import type { NormalizedSyncConflictItem } from '../types/api';
import {
  formatSyncOperationType,
  processingStatusVariant,
  reconciliationBadgeMeta,
} from './syncAdminSchemas';

export interface SyncConflictRowProps {
  item: NormalizedSyncConflictItem;
  isSelected: boolean;
  disabled?: boolean;
  onSelect: (operationId: string) => void;
}

export function SyncConflictRow({
  item,
  isSelected,
  disabled = false,
  onSelect,
}: SyncConflictRowProps) {
  const statusMeta = getEnumLabelMeta(item.processing_status);
  const recMeta =
    item.reconciliation_status !== 'NONE'
      ? reconciliationBadgeMeta(item.reconciliation_status)
      : null;
  const summary = item.document_summary;
  const branchLabel = formatBranchLabel({
    branch_code: item.branch_code,
    name: item.branch_name,
    branch_id: item.branch_id,
  });

  const handleSelect = () => {
    if (!disabled) onSelect(item.operation_id);
  };

  return (
    <TableRow
      onClick={handleSelect}
      className={
        isSelected
          ? `bg-primary-soft/60 hover:bg-primary-soft/70 ${disabled ? 'cursor-not-allowed opacity-70' : 'cursor-pointer'}`
          : disabled
            ? 'cursor-not-allowed opacity-70'
            : 'cursor-pointer'
      }
    >
      <TableCell>
        <button
          type="button"
          disabled={disabled}
          onClick={(event) => {
            event.stopPropagation();
            handleSelect();
          }}
          aria-pressed={isSelected}
          className="focus-visible:ring-primary/40 flex w-full cursor-pointer flex-col items-start gap-1 rounded-sm text-left focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed"
        >
          <span className="text-text font-semibold">{branchLabel}</span>
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-text-secondary tabular-nums">
              Item #{item.branch_sequence}
            </span>
            {item.is_head_of_line ? (
              <Badge variant="info" dot>
                Needs attention first
              </Badge>
            ) : null}
          </div>
        </button>
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-1">
          <span className="text-text font-semibold">
            {formatSyncOperationType(item.operation_type)}
          </span>
          {summary.is_payload_corrupt ? (
            <Badge variant="danger" className="w-fit">
              Unreadable offline record
            </Badge>
          ) : (
            <div className="text-text-secondary flex flex-wrap items-center gap-x-2 gap-y-0.5 tabular-nums">
              {summary.document_no ? <span>{summary.document_no}</span> : null}
              <span>
                {summary.line_count}{' '}
                {summary.line_count === 1 ? 'item' : 'items'}
              </span>
              {summary.total_amount !== null ? (
                <span>{formatCurrencyAmount(summary.total_amount)}</span>
              ) : null}
              {summary.total_amount === null &&
              summary.total_quantity_base !== null ? (
                <span>Qty {formatQuantity(summary.total_quantity_base)}</span>
              ) : null}
            </div>
          )}
        </div>
      </TableCell>
      <TableCell>
        <div className="flex flex-col gap-1.5">
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant={processingStatusVariant(item.processing_status)}>
              {statusMeta.label}
            </Badge>
            {item.last_error_code === 'DEPENDENCY_PARKED' ? (
              <Badge variant="warning">Waiting on parked item</Badge>
            ) : null}
            {recMeta ? (
              <Badge variant={recMeta.variant}>{recMeta.label}</Badge>
            ) : null}
          </div>
          <span className="text-caption text-text-muted">
            {formatUtcTimestamp(item.received_at, '—')}
          </span>
          {item.last_error_message ? (
            <p
              className="text-caption text-text-secondary max-w-xs [overflow-wrap:anywhere]"
              title={item.last_error_code ?? undefined}
            >
              {item.last_error_message}
            </p>
          ) : null}
        </div>
      </TableCell>
      <TableCell className="text-right">
        <span
          className={`text-caption font-semibold ${isSelected ? 'text-primary' : 'text-text-secondary'}`}
        >
          {isSelected ? 'Selected' : 'Select'}
        </span>
      </TableCell>
    </TableRow>
  );
}
