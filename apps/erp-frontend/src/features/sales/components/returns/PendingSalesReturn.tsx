import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import type { PosPendingAttemptRecord } from '../../../../lib/api/posSessionStorage';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
} from '../../../../types/api';
import { parsePendingReturn } from '../../schemas/salesReturnSchema';

interface PendingSalesReturnProps {
  attempt: PosPendingAttemptRecord;
  invoice: NormalizedSalesInvoice;
  error: string | null;
  busy: boolean;
  onRetry: (payload: CreateSalesReturnRequest, key: string) => Promise<void>;
}

export function PendingSalesReturn({
  attempt,
  invoice,
  error,
  busy,
  onRetry,
}: PendingSalesReturnProps) {
  const payload = parsePendingReturn(attempt.signature, invoice.invoice_id);
  return (
    <Alert variant="warning" title="Pending sales return">
      <div className="flex flex-col items-start gap-2">
        <p>
          The previous return for invoice {invoice.invoice_no} may already have
          been posted.
        </p>
        {payload ? (
          <>
            <p>
              Reason: {payload.reason_code}. Cash refund:{' '}
              {payload.issue_cash_refund === false ? 'No' : 'Yes'}.
            </p>
            <ul>
              {payload.lines.map((line, index) => (
                <li key={index}>
                  {invoice.lines.find(
                    (sold) => sold.invoice_line_id === line.invoice_line_id
                  )?.product_name ?? line.invoice_line_id}{' '}
                  · {line.quantity_base} base units · {line.disposition}
                </li>
              ))}
            </ul>
            <Button
              disabled={busy}
              isLoading={busy}
              onClick={() => void onRetry(payload, attempt.idempotencyKey)}
            >
              Retry original return
            </Button>
          </>
        ) : (
          <p>
            The saved request could not be read. Check the return history for
            this invoice before contacting support.
          </p>
        )}
        {error && <p>{error}</p>}
      </div>
    </Alert>
  );
}
