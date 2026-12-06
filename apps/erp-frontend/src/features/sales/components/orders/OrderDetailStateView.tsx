import { RefreshCw } from 'lucide-react';
import { Link } from 'react-router-dom';
import { ArrowLeft } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { PageHeading } from '../../../../components/ui/PageHeading';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { formatSalesOrderQueryError } from '../../schemas/salesOrderErrorMapper';

export interface OrderDetailStateViewProps {
  mode: 'denied' | 'missing-id' | 'loading' | 'error';
  ordersPath: string;
  error?: unknown;
  onRetry?: () => void;
}

export function OrderDetailStateView({
  mode,
  ordersPath,
  error,
  onRetry,
}: OrderDetailStateViewProps) {
  const backLink = (
    <Link
      to={ordersPath}
      className="border-border-strong bg-surface text-text hover:bg-background text-body inline-flex min-h-9 items-center gap-2 rounded-sm border px-3.5 font-semibold"
    >
      <ArrowLeft className="h-4 w-4" aria-hidden="true" />
      Back to Sales Orders
    </Link>
  );

  if (mode === 'loading') {
    return (
      <div className="flex flex-col gap-4" aria-label="Loading sales order">
        <Skeleton className="h-12 w-64" />
        <Skeleton className="h-40 w-full" />
        <Skeleton className="h-56 w-full" />
      </div>
    );
  }

  if (mode === 'missing-id') {
    return (
      <EmptyState
        title="Missing order identifier"
        description="Select a sales order from the orders list to view its details."
        action={backLink}
      />
    );
  }

  if (mode === 'denied') {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Sales Orders"
          title="Order Details"
          actions={backLink}
        />
        <Alert variant="danger" title="Access denied">
          Your account does not have the required sales:read permission.
        </Alert>
      </div>
    );
  }

  const errorView = formatSalesOrderQueryError(error);
  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales Orders"
        title="Order Details"
        actions={backLink}
      />
      <Alert variant="danger" title={errorView.title}>
        <div className="flex flex-col items-start gap-2">
          <p>{errorView.message}</p>
          {errorView.retryable && onRetry ? (
            <Button
              variant="secondary"
              leadingIcon={
                <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
              }
              onClick={onRetry}
            >
              Retry
            </Button>
          ) : null}
        </div>
      </Alert>
    </div>
  );
}
