import { useReturnWindowStart } from '../../hooks/useSalesBusinessDate';
import { ReturnWindowHint } from '../invoices/ReturnWindowHint';
import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { formatCurrencyAmount, formatDateTime } from './returnDisplay';

export interface ReturnInvoiceContextBarProps {
  invoice: NormalizedSalesInvoice;
  buildInvoiceDetailPath: (id: string) => string;
  disabled: boolean;
  onChangeInvoice: () => void;
}

export function ReturnInvoiceContextBar({
  invoice,
  buildInvoiceDetailPath,
  disabled,
  onChangeInvoice,
}: ReturnInvoiceContextBarProps) {
  const fromDate = useReturnWindowStart(invoice.branch_id);
  return (
    <div className="border-border bg-primary-soft/60 flex flex-wrap items-center justify-between gap-3 rounded-md border px-3.5 py-2.5">
      <div className="flex flex-col gap-0.5">
        <div className="flex flex-wrap items-center gap-2">
          <ReturnWindowHint issuedAt={invoice.issued_at} fromDate={fromDate} />
          <span className="text-body text-text font-semibold">
            Invoice{' '}
            <Link
              to={buildInvoiceDetailPath(invoice.invoice_id)}
              className="text-primary hover:underline"
            >
              {invoice.invoice_no}
            </Link>
          </span>
          <span className="text-body-sm text-text-secondary">
            Issued {formatDateTime(invoice.issued_at)} · Total{' '}
            {formatCurrencyAmount(invoice.grand_total, invoice.currency_code)}
          </span>
        </div>
        <span className="text-body-sm text-text-muted">
          Select lines and enter return quantities in product units. Remaining
          returnable quantity and the 14-day return window are verified by the
          server.
        </span>
      </div>
      <Button variant="secondary" disabled={disabled} onClick={onChangeInvoice}>
        Change invoice
      </Button>
    </div>
  );
}
