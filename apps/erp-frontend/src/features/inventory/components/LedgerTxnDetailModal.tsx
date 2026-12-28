import { useMemo } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Modal } from '../../../components/ui/Modal';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../components/ui/Table';
import { isManuallyReversibleTxnType } from '../../../lib/api/catalogInventoryNormalizers';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  getInventoryTxnTypeLabel,
  humanizeEnumCode,
} from '../../../lib/formatters/enumLabels';
import type { InventoryTxn } from '../../../types/api';
import { useReversalEligibility } from '../hooks/useInventoryQueries';
import {
  buildLedgerTxnMetaRows,
  formatLedgerTxnLines,
  getTxnStatusBadgeVariant,
  getTxnTypeBadgeVariant,
  NUMERIC_LINE_HEADERS,
  type LedgerLookupFormatters,
} from '../hooks/useLedgerHistoryState';
export interface LedgerTxnDetailModalProps {
  open: boolean;
  txn: InventoryTxn | null;
  canWriteAdjustments: boolean;
  lookups: LedgerLookupFormatters;
  txnNumbersById?: ReadonlyMap<string, string>;
  onClose: () => void;
  onReverseTransaction: (txn: InventoryTxn) => void;
}

export function LedgerTxnDetailModal({
  open,
  txn,
  canWriteAdjustments,
  lookups,
  txnNumbersById,
  onClose,
  onReverseTransaction,
}: LedgerTxnDetailModalProps) {
  const manual =
    txn !== null && isManuallyReversibleTxnType(txn.transaction_type);
  const { query, canReverse, reversed } = useReversalEligibility(
    txn?.branch_id ?? '',
    open && canWriteAdjustments && manual && txn.status === 'POSTED'
  );
  const retry = () => void query.refetch();

  const metaRows = useMemo(
    () =>
      txn
        ? buildLedgerTxnMetaRows(txn, lookups.getEmployeeLabel, txnNumbersById)
        : [],
    [txn, lookups, txnNumbersById]
  );
  const lineRows = useMemo(
    () => (txn ? formatLedgerTxnLines(txn, lookups) : []),
    [txn, lookups]
  );
  const nonManualGuidance =
    txn?.transaction_type === 'PURCHASE_RECEIPT' ||
    txn?.transaction_type === 'VENDOR_RETURN_OUT'
      ? 'This movement cannot be reversed manually. Manage receiving and vendor returns through Purchasing.'
      : 'This movement cannot be reversed manually. Correct sales and returns through Sales Returns.';

  const reversalCheckError =
    manual && canWriteAdjustments && query.isError
      ? queryErrorFeedback(query.error, {
          fallbackTitle: 'Could not verify undo eligibility',
          fallbackMessage:
            'Could not verify whether this entry can still be undone.',
        })
      : null;

  return (
    <Modal
      size="xl"
      open={open}
      onClose={onClose}
      eyebrow="Ledger transaction"
      title={txn ? txn.transaction_no : 'Transaction details'}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Close
          </Button>
          {txn && canReverse(txn) ? (
            <Button variant="primary" onClick={() => onReverseTransaction(txn)}>
              Undo Entry
            </Button>
          ) : null}
        </>
      }
    >
      {!txn ? (
        <EmptyState
          title="Transaction not found"
          description="Select a ledger transaction to inspect its lines."
        />
      ) : (
        <div className="flex flex-col gap-4">
          {txn.status === 'POSTED' ? (
            <Alert variant="info" title="Completed stock entry">
              {reversed.has(txn.inventory_txn_id)
                ? 'This entry has already been undone.'
                : manual
                  ? 'Completed entries stay in history. Manual stock entries can be undone to cancel their effect.'
                  : nonManualGuidance}
            </Alert>
          ) : null}
          {txn.status === 'POSTED' && reversalCheckError ? (
            <Alert
              variant="warning"
              title={reversalCheckError.title}
              supportRef={reversalCheckError.supportRef}
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span>{reversalCheckError.message}</span>
                {reversalCheckError.isRetryable ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    isLoading={query.isFetching}
                    onClick={retry}
                  >
                    Retry check
                  </Button>
                ) : null}
              </div>
            </Alert>
          ) : null}
          <dl className="border-border bg-background grid grid-cols-2 gap-3 rounded-md border p-3">
            <div>
              <dt className="text-caption text-text-muted uppercase">Type</dt>
              <dd className="mt-1">
                <Badge variant={getTxnTypeBadgeVariant(txn.transaction_type)}>
                  {getInventoryTxnTypeLabel(txn.transaction_type)}
                </Badge>
              </dd>
            </div>
            <div>
              <dt className="text-caption text-text-muted uppercase">Status</dt>
              <dd className="mt-1">
                <Badge variant={getTxnStatusBadgeVariant(txn.status)} dot>
                  {humanizeEnumCode(txn.status)}
                </Badge>
              </dd>
            </div>
            {metaRows.map((row) => (
              <div key={row.label} className={row.wrapClass}>
                <dt className="text-caption text-text-muted uppercase">
                  {row.label}
                </dt>
                <dd className={row.valueClass} title={row.title}>
                  {row.value}
                </dd>
              </div>
            ))}
          </dl>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Product</TableHead>
                <TableHead>Location</TableHead>
                <TableHead>Batch</TableHead>
                {NUMERIC_LINE_HEADERS.map((h) => (
                  <TableHead key={h} numeric>
                    {h}
                  </TableHead>
                ))}
              </TableRow>
            </TableHeader>
            <TableBody>
              {lineRows.map((row) => (
                <TableRow key={row.id}>
                  <TableCell>{row.product}</TableCell>
                  <TableCell>{row.location}</TableCell>
                  <TableCell className="font-mono">{row.batch}</TableCell>
                  <TableCell numeric className="tabular-nums">
                    {row.entered}
                  </TableCell>
                  <TableCell numeric className="tabular-nums">
                    {row.conversion}
                  </TableCell>
                  <TableCell
                    numeric
                    className={`font-semibold tabular-nums ${
                      row.deltaValue > 0
                        ? 'text-success'
                        : row.deltaValue < 0
                          ? 'text-danger'
                          : 'text-text'
                    }`}
                  >
                    {row.delta}
                  </TableCell>
                  <TableCell numeric className="tabular-nums">
                    {row.cost}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </div>
      )}
    </Modal>
  );
}
