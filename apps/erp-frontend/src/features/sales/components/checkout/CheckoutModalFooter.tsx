import { FileText } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { PosKeyHint } from '../PosKeyHint';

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
          <span>Close</span>
          <PosKeyHint ariaHidden>Esc</PosKeyHint>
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
            <span>New Sale</span>{' '}
            <PosKeyHint tone="on-primary" wrapParensForSr>
              Enter
            </PosKeyHint>
          </Button>
        ) : null}
      </>
    );
  }

  return (
    <>
      <Button variant="secondary" disabled={isBusy} onClick={onClose}>
        <span>Cancel</span>
        <PosKeyHint ariaHidden>Esc</PosKeyHint>
      </Button>
      <Button type="submit" form={formId} isLoading={isBusy} disabled={isBusy}>
        Complete Cash Checkout
      </Button>
    </>
  );
}
