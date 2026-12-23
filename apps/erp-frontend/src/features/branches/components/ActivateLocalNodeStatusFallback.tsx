import { RefreshCw } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Skeleton } from '../../../components/ui/Skeleton';

export interface ActivateLocalNodeStatusFallbackProps {
  isPending: boolean;
  errorMessage?: string;
  onRetry: () => void;
}

export function ActivateLocalNodeStatusFallback({
  isPending,
  errorMessage,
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
    <Alert variant="danger" title="Unable to reach Branch Terminal">
      <p>{errorMessage ?? 'Unable to load Branch Terminal status.'}</p>
      <Button
        variant="secondary"
        className="mt-2"
        leadingIcon={<RefreshCw className="h-4 w-4" />}
        onClick={onRetry}
      >
        Retry
      </Button>
    </Alert>
  );
}
