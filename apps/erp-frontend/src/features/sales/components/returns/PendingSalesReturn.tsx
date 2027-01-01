import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import type { PosPendingAttemptRecord } from '../../../../lib/api/posSessionStorage';
import {
  getReturnDispositionLabel,
  humanizeEnumCode,
} from '../../../../lib/formatters/enumLabels';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
  SalesReturnLineRequest,
} from '../../../../types/api';
import { parsePendingReturn } from '../../schemas/salesReturnSchema';
import { formatQuantityValue } from './returnDisplay';

interface PendingSalesReturnProps {
  attempt: PosPendingAttemptRecord;
  invoice: NormalizedSalesInvoice;
  error: ErrorFeedback | null;
  busy: boolean;
  onRetry: (payload: CreateSalesReturnRequest, key: string) => Promise<void>;
  onDiscard: () => void;
  onChangeInvoice: () => void;
}

function formatPendingLineQty(
  line: SalesReturnLineRequest,
  invoice: NormalizedSalesInvoice
): string {
  const sold = invoice.lines.find(
    (item) => item.invoice_line_id === line.invoice_line_id
  );
  if (line.entered_qty != null) {
    const unitLabel =
      sold && sold.product_uom_id === line.entered_uom_id
        ? sold.uom_code?.trim() || 'units'
        : 'units';
    return `${formatQuantityValue(line.entered_qty)} ${unitLabel}`;
  }
  return `${formatQuantityValue(line.quantity_base)} base units`;
}

export function PendingSalesReturn({
  attempt,
  invoice,
  error,
  busy,
  onRetry,
  onDiscard,
  onChangeInvoice,
}: PendingSalesReturnProps) {
  const payload = parsePendingReturn(attempt.signature, invoice.invoice_id);
  return (
    <Alert
      supportRef={error?.supportRef}
      variant="warning"
      title="Pending sales return"
    >
      <div className="flex flex-col items-start gap-2">
        <p>
          The previous return for invoice {invoice.invoice_no} may already have
          been posted.
        </p>
        {payload ? (
          <>
            <p>
              Reason: {humanizeEnumCode(payload.reason_code)}. Cash refund:{' '}
              {payload.issue_cash_refund === false ? 'No' : 'Yes'}.
            </p>
            <ul>
              {payload.lines.map((line, index) => (
                <li key={`${line.invoice_line_id}-${index}`}>
                  {invoice.lines.find(
                    (sold) => sold.invoice_line_id === line.invoice_line_id
                  )?.product_name ?? `Line ${index + 1}`}{' '}
                  · {formatPendingLineQty(line, invoice)} ·{' '}
                  {getReturnDispositionLabel(line.disposition)}
                </li>
              ))}
            </ul>
          </>
        ) : (
          <p>
            The saved request could not be read. Check the return history for
            this invoice before contacting support or discarding this attempt.
          </p>
        )}
        <p className="text-body-sm text-text-secondary">
          Verify Returns History for invoice {invoice.invoice_no} before
          discarding so you do not post a duplicate return.
        </p>
        <div className="flex flex-wrap items-center gap-2 pt-1">
          {payload ? (
            <Button
              disabled={busy}
              isLoading={busy}
              onClick={() => void onRetry(payload, attempt.idempotencyKey)}
            >
              Retry original return
            </Button>
          ) : null}
          <Button variant="secondary" disabled={busy} onClick={onDiscard}>
            Discard pending attempt
          </Button>
          <Button variant="ghost" disabled={busy} onClick={onChangeInvoice}>
            Choose another invoice
          </Button>
        </div>
        {error && <p>{error.message}</p>}
      </div>
    </Alert>
  );
}
