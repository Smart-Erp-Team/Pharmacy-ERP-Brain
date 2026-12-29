import { RefreshCw } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Skeleton } from '../../../components/ui/Skeleton';

export interface ActivateLocalNodeStatusFallbackProps {
  isPending: boolean;
  title?: string;
  errorMessage?: string;
  supportRef?: string;
  isRetryable?: boolean;
  onRetry: () => void;
}

export function ActivateLocalNodeStatusFallback({
  isPending,
  title = 'Unable to reach Branch Terminal',
  errorMessage,
  supportRef,
  isRetryable = true,
  onRetry,
}: ActivateLocalNodeStatusFallbackProps) {
  if (isPending) {
    return (
      <div className="flex flex-col gap-3" aria-busy="true">
        <Skeleton className="h-14 w-full" />
        <Skeleton className="h-10 w-full" />
        <Skeleton className="h-10 w-full" />
      </div>
    );
  }

  return (
    <Alert variant="danger" title={title} supportRef={supportRef}>
      <p>{errorMessage ?? 'Unable to load Branch Terminal status.'}</p>
      {isRetryable ? (
        <Button
          variant="secondary"
          size="sm"
          className="mt-2"
          leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={onRetry}
        >
          Retry
        </Button>
      ) : null}
    </Alert>
  );
}
