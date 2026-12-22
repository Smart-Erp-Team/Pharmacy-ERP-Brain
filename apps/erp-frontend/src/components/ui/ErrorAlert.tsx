import type { ErrorFeedback } from '../../lib/api/errorFormatting';
import { Alert } from './Alert';
import { Button } from './Button';

interface ErrorAlertProps {
  title: string;
  error: ErrorFeedback | null;
  isRetrying?: boolean;
  onRetry?: () => void;
}

export function ErrorAlert({
  title,
  error,
  isRetrying = false,
  onRetry,
}: ErrorAlertProps) {
  if (!error) return null;
  return (
    <Alert variant="danger" title={title} supportRef={error.supportRef}>
      {onRetry ? (
        <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <span>{error.message}</span>
          <Button
            variant="secondary"
            isLoading={isRetrying}
            disabled={isRetrying}
            onClick={onRetry}
          >
            Retry
          </Button>
        </div>
      ) : (
        error.message
      )}
    </Alert>
  );
}
