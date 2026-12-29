import { ArrowLeft } from 'lucide-react';
import { SalesPrintButton } from '../SalesPrintButton';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { useReturnWindowStart } from '../../hooks/useSalesBusinessDate';
import { ReturnWindowHint } from './ReturnWindowHint';
import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { PageHeading } from '../../../../components/ui/PageHeading';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { humanizeEnumCode } from '../../../../lib/formatters/enumLabels';
import { createDetailReturnState } from '../../../../lib/navigationState';
import {
  formatPaymentStatusLabel,
  getInvoiceStatusBadgeVariant,
  getPaymentStatusBadgeVariant,
} from './invoiceFormatters';

export interface SalesInvoiceDetailHeaderProps {
  invoice: NormalizedSalesInvoice;
  branchLabel: string;
  invoicesPath: string;
  backLabel?: string;
  currentInvoicePath?: string;
  orderDetailPath: string;
  createReturnPath: string | null;
}

export function SalesInvoiceDetailHeader({
  invoice,
  branchLabel,
  invoicesPath,
  backLabel = 'Back to invoices',
  currentInvoicePath,
  orderDetailPath,
  createReturnPath,
}: SalesInvoiceDetailHeaderProps) {
  const fromDate = useReturnWindowStart(
    invoice.branch_id,
    Boolean(createReturnPath)
  );
  const isOutsideWindow = Date.parse(invoice.issued_at) < Date.parse(fromDate);
  const isFullyRefunded = invoice.payment_status === 'REFUNDED';
  const canReturn =
    Boolean(createReturnPath) && !isOutsideWindow && !isFullyRefunded;
  return (
    <PageHeading
      eyebrow="Sales"
      title={invoice.invoice_no}
      copyLabel="invoice number"
      description={`${branchLabel} · Currency ${invoice.currency_code}`}
      status={
        <div className="flex flex-wrap items-center gap-2">
          <ReturnWindowHint issuedAt={invoice.issued_at} fromDate={fromDate} />
          <Badge variant={getInvoiceStatusBadgeVariant(invoice.status)}>
            {humanizeEnumCode(invoice.status)}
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
        <div className="no-print flex flex-wrap items-center gap-2">
          <SalesPrintButton documentName="Invoice" />
          <Link
            to={invoicesPath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
            {backLabel}
          </Link>
          <Link
            to={orderDetailPath}
            state={
              currentInvoicePath
                ? createDetailReturnState(currentInvoicePath, 'Back to Invoice')
                : undefined
            }
            className={buttonVariants({ variant: 'secondary' })}
          >
            View source order
          </Link>
          {canReturn && createReturnPath ? (
            <Link
              to={createReturnPath}
              className={buttonVariants({ variant: 'primary' })}
            >
              Create Return
            </Link>
          ) : null}
        </div>
      }
    />
  );
}
