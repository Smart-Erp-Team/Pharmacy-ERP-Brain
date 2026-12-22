import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { Link } from 'react-router-dom';
import { PageHeading } from '../../../../components/ui/PageHeading';
import type { RuntimeMode } from '../../../../types/api';

export interface SalesInvoicesHeaderProps {
  runtime: RuntimeMode | null;
  returnsPath: string;
}

export function SalesInvoicesHeader({
  runtime: _runtime,
  returnsPath,
}: SalesInvoicesHeaderProps) {
  void _runtime;
  return (
    <PageHeading
      eyebrow="Sales & POS"
      title="Sales Invoices"
      description="Read-only register of issued POS invoices, cash payments, and refund totals."
      actions={
        <Link
          to={returnsPath}
          className={buttonVariants({ variant: 'secondary' })}
        >
          Sales returns
        </Link>
      }
    />
  );
}
