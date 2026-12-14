import { useReturnWindowStart } from '../../hooks/useSalesBusinessDate';
import { ReturnWindowHint } from './ReturnWindowHint';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { PageHeading } from '../../../../components/ui/PageHeading';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import {
  formatPaymentStatusLabel,
  getInvoiceStatusBadgeVariant,
  getPaymentStatusBadgeVariant,
} from './invoiceFormatters';

export interface SalesInvoiceDetailHeaderProps {
  invoice: NormalizedSalesInvoice;
  branchLabel: string;
  invoicesPath: string;
  orderDetailPath: string;
  createReturnPath: string | null;
}

const SECONDARY_LINK_CLASS =
  'border-border-strong bg-surface text-body text-text hover:bg-background focus-visible:ring-primary/40 inline-flex min-h-9 items-center justify-center rounded-sm border px-3.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none';

const PRIMARY_LINK_CLASS =
  'bg-primary text-body hover:bg-primary-hover focus-visible:ring-primary/40 inline-flex min-h-9 items-center justify-center rounded-sm px-3.5 font-semibold text-white transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none';

export function SalesInvoiceDetailHeader({
  invoice,
  branchLabel,
  invoicesPath,
  orderDetailPath,
  createReturnPath,
}: SalesInvoiceDetailHeaderProps) {
  const fromDate = useReturnWindowStart(invoice.branch_id);
  return (
    <PageHeading
      eyebrow="Sales Invoice"
      title={invoice.invoice_no}
      description={`${branchLabel} · Currency ${invoice.currency_code}`}
      status={
        <div className="flex flex-wrap items-center gap-2">
          <ReturnWindowHint issuedAt={invoice.issued_at} fromDate={fromDate} />
          <Badge variant={getInvoiceStatusBadgeVariant(invoice.status)}>
            {invoice.status}
          </Badge>
          <Badge
            variant={getPaymentStatusBadgeVariant(invoice.payment_status)}
            dot
          >
            {formatPaymentStatusLabel(invoice.payment_status)}
          </Badge>
        </div>
      }
      actions={
        <div className="flex flex-wrap items-center gap-2">
          <Link to={invoicesPath} className={SECONDARY_LINK_CLASS}>
            Back to invoices
          </Link>
          <Link to={orderDetailPath} className={SECONDARY_LINK_CLASS}>
            View source order
          </Link>
          {createReturnPath ? (
            <Link to={createReturnPath} className={PRIMARY_LINK_CLASS}>
              Create Return
            </Link>
          ) : null}
        </div>
      }
    />
  );
}
