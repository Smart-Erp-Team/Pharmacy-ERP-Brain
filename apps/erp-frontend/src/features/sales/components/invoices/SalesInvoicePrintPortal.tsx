import { useEffect, useRef } from 'react';
import { useAuth } from '../../../../hooks/useAuth';
import {
  formatFriendlyApiErrorMessage,
  getServerSupportTraceId,
} from '../../../../lib/api/errorFormatting';
import { toast } from '../../../../lib/toast';
import { useSalesInvoiceQuery } from '../../hooks/useSalesInvoices';
import { ThermalReceiptLayout } from '../ThermalReceiptLayout';
import { buildInvoiceThermalReceiptProps } from '../thermalReceiptBuilders';

export interface SalesInvoicePrintPortalProps {
  readonly invoiceId: string | null;
  readonly branchLabel: string;
  readonly onDone: () => void;
}

/**
 * Loads a single invoice via TanStack Query and prints its thermal receipt
 * (including QR code) directly from the Sales & Returns list without navigation.
 */
export function SalesInvoicePrintPortal({
  invoiceId,
  branchLabel,
  onDone,
}: SalesInvoicePrintPortalProps) {
  const { organizationCode } = useAuth();
  const printedIdRef = useRef<string | null>(null);
  const query = useSalesInvoiceQuery(invoiceId ?? undefined, {
    enabled: Boolean(invoiceId),
  });

  useEffect(() => {
    if (!invoiceId) {
      printedIdRef.current = null;
      return;
    }
    if (query.isError) {
      toast.error(
        formatFriendlyApiErrorMessage(
          query.error,
          'Could not load invoice receipt for printing.'
        ),
        { supportRef: getServerSupportTraceId(query.error) }
      );
      onDone();
    }
  }, [invoiceId, onDone, query.error, query.isError]);

  const loadedInvoice =
    invoiceId && query.data?.invoice_id === invoiceId ? query.data : null;

  useEffect(() => {
    if (!loadedInvoice || printedIdRef.current === loadedInvoice.invoice_id) {
      return;
    }
    printedIdRef.current = loadedInvoice.invoice_id;
    let cleared = false;
    const finish = () => {
      if (cleared) return;
      cleared = true;
      onDone();
    };
    window.addEventListener('afterprint', finish, { once: true });
    const frame = window.requestAnimationFrame(() => {
      window.print();
    });
    const fallbackTimer = window.setTimeout(finish, 1500);
    return () => {
      window.cancelAnimationFrame(frame);
      window.clearTimeout(fallbackTimer);
      window.removeEventListener('afterprint', finish);
    };
  }, [loadedInvoice, onDone]);

  if (!loadedInvoice) {
    return null;
  }

  const receiptProps = buildInvoiceThermalReceiptProps(
    loadedInvoice,
    organizationCode,
    branchLabel
  );

  return (
    <div className="sales-document hidden print:block">
      <ThermalReceiptLayout {...receiptProps} />
    </div>
  );
}
