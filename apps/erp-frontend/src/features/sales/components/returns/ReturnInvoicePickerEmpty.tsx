import { Link } from 'react-router-dom';
import { Button } from '../../../../components/ui/Button';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { EmptyState } from '../../../../components/ui/EmptyState';

export interface ReturnInvoicePickerEmptyProps {
  hasSearch: boolean;
  recent: boolean;
  invoicesPath: string;
  onClearSearch: () => void;
  onShowOlder: () => void;
}

export function ReturnInvoicePickerEmpty({
  hasSearch,
  recent,
  invoicesPath,
  onClearSearch,
  onShowOlder,
}: ReturnInvoicePickerEmptyProps) {
  return (
    <EmptyState
      title="No invoices found for this branch"
      description="Try another invoice number, turn off the date filter, or browse all sales invoices."
      action={
        <div className="flex flex-wrap items-center justify-center gap-2">
          {hasSearch ? (
            <Button variant="secondary" onClick={onClearSearch}>
              Clear search
            </Button>
          ) : recent ? (
            <Button variant="secondary" onClick={onShowOlder}>
              Show older invoices
            </Button>
          ) : null}
          <Link
            to={invoicesPath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            View sales invoices
          </Link>
        </div>
      }
    />
  );
}
