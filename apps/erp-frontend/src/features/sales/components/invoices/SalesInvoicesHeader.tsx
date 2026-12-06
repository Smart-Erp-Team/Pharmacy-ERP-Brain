import { Link } from 'react-router-dom';
import { Badge } from '../../../../components/ui/Badge';
import { PageHeading } from '../../../../components/ui/PageHeading';
import type { RuntimeMode } from '../../../../types/api';

export interface SalesInvoicesHeaderProps {
  runtime: RuntimeMode | null;
  returnsPath: string;
}

export function SalesInvoicesHeader({
  runtime,
  returnsPath,
}: SalesInvoicesHeaderProps) {
  return (
    <PageHeading
      eyebrow="Operations · Sales"
      title="Sales Invoices"
      description="Read-only register of issued POS invoices, cash payments, and refund totals."
      status={
        runtime ? (
          <Badge variant="neutral" dot>
            {runtime === 'Cloud' ? 'Cloud · Read-only' : 'BranchLocal'}
          </Badge>
        ) : undefined
      }
      actions={
        <Link
          to={returnsPath}
          className="border-border-strong bg-surface text-body text-text hover:bg-background inline-flex min-h-9 items-center justify-center rounded-sm border px-3.5 font-semibold"
        >
          Sales returns
        </Link>
      }
    />
  );
}
