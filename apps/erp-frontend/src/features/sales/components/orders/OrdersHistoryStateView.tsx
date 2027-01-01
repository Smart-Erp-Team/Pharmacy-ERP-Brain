import { RefreshCw } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { formatSalesOrderQueryError } from '../../schemas/salesOrderErrorMapper';

export interface OrdersHistoryStateViewProps {
  mode: 'loading' | 'error' | 'empty';
  error?: unknown;
  hasActiveFilters: boolean;
  onRetry: () => void;
  onClearFilters: () => void;
  onStartNewDraft?: () => void;
}

export function OrdersHistoryStateView({
  mode,
  error,
  hasActiveFilters,
  onRetry,
  onClearFilters,
  onStartNewDraft,
}: OrdersHistoryStateViewProps) {
  if (mode === 'loading') {
    return (
      <div
        role="status"
        aria-busy="true"
        className="flex flex-col gap-2.5 p-4"
        aria-label="Loading orders"
      >
        {Array.from({ length: 5 }, (_, index) => (
          <Skeleton key={index} className="h-9 w-full" />
        ))}
      </div>
    );
  }

  if (mode === 'error') {
    const errorView = formatSalesOrderQueryError(
      error,
      'Unable to load sales orders'
    );
    return (
      <div className="p-4">
        <Alert
          variant="danger"
          title={errorView.title}
          supportRef={errorView.supportRef}
        >
          <div className="flex flex-col items-start gap-2">
            <p>{errorView.message}</p>
            {errorView.retryable ? (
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

  return (
    <EmptyState
      title="No sales orders found"
      description={
        hasActiveFilters
          ? 'No orders match your current filter selection.'
          : 'There are no POS sales orders recorded for this branch yet.'
      }
      action={
        hasActiveFilters ? (
          <Button variant="secondary" onClick={onClearFilters}>
            Clear filters
          </Button>
        ) : onStartNewDraft ? (
          <Button onClick={onStartNewDraft}>New Draft</Button>
        ) : undefined
      }
    />
  );
}
