import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { FileText } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';

export interface CheckoutModalFooterProps {
  formId: string;
  invoiceDetailPath: string | null;
  isBusy: boolean;
  onClose: () => void;
  onNewSale?: () => void;
}

export function CheckoutModalFooter({
  formId,
  invoiceDetailPath,
  isBusy,
  onClose,
  onNewSale,
}: CheckoutModalFooterProps) {
  if (invoiceDetailPath !== null) {
    return (
      <>
        <Button variant="secondary" onClick={onClose}>
          Close
        </Button>
        <Link
          to={invoiceDetailPath}
          className={buttonVariants({
            variant: onNewSale ? 'secondary' : 'primary',
          })}
        >
          <FileText className="h-4 w-4" aria-hidden="true" />
          View Invoice
        </Link>
        {onNewSale ? (
          <Button variant="primary" onClick={onNewSale}>
            New Sale (Enter)
          </Button>
        ) : null}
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
