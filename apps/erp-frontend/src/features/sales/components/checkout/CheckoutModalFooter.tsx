import { FileText } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';

export interface CheckoutModalFooterProps {
  formId: string;
  invoiceDetailPath: string | null;
  isBusy: boolean;
  onClose: () => void;
}

export function CheckoutModalFooter({
  formId,
  invoiceDetailPath,
  isBusy,
  onClose,
}: CheckoutModalFooterProps) {
  if (invoiceDetailPath !== null) {
    return (
      <>
        <Button variant="secondary" onClick={onClose}>
          Close
        </Button>
        <Link
          to={invoiceDetailPath}
          className="bg-primary hover:bg-primary-hover text-body inline-flex min-h-9 items-center justify-center gap-2 rounded-sm px-3.5 font-semibold text-white transition-colors"
        >
          <FileText className="h-4 w-4" aria-hidden="true" />
          View Invoice
        </Link>
      </>
    );
  }

  return (
    <>
      <Button variant="secondary" disabled={isBusy} onClick={onClose}>
        Cancel
      </Button>
      <Button type="submit" form={formId} isLoading={isBusy} disabled={isBusy}>
        Complete Cash Checkout
      </Button>
    </>
  );
}
