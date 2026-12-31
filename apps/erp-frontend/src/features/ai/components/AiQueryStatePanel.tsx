import type { ReactNode } from 'react';
import { Sparkles } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { BrainErrorFeedback } from '../../../lib/api/brainErrorFormatting';

export interface AiQueryStatePanelProps {
  readonly isOffline: boolean;
  readonly isPending: boolean;
  readonly isFetching: boolean;
  readonly isEmpty: boolean;
  readonly errorFeedback: BrainErrorFeedback | null;
  readonly onRetry: () => void;
  readonly offlineTitle: string;
  readonly offlineMessage: string;
  readonly loadingLabel: string;
  readonly emptyTitle: string;
  readonly emptyDescription: string;
  readonly emptyAction?: ReactNode;
  readonly padded?: boolean;
  readonly children: ReactNode;
}

/** Shared offline / loading / error-with-retry / empty state shell for AI list panels. */
export function AiQueryStatePanel({
  isOffline,
  isPending,
  isFetching,
  isEmpty,
  errorFeedback,
  onRetry,
  offlineTitle,
  offlineMessage,
  loadingLabel,
  emptyTitle,
  emptyDescription,
  emptyAction,
  padded = false,
  children,
}: AiQueryStatePanelProps) {
  const wrapClass = padded ? 'p-5' : '';

  if (isOffline) {
    return (
      <div className={wrapClass}>
        <Alert variant="ai" title={offlineTitle}>
          {offlineMessage}
        </Alert>
      </div>
    );
  }
  if (isPending) {
    return (
      <div
        role="status"
        aria-busy="true"
        aria-label={loadingLabel}
        className={`flex flex-col gap-2.5 ${wrapClass}`.trim()}
      >
        <Skeleton className="h-20 w-full" />
        <Skeleton className="h-20 w-full" />
        <Skeleton className="h-20 w-full" />
      </div>
    );
  }
  if (errorFeedback) {
    return (
      <div className={wrapClass}>
        <Alert
          variant="ai"
          title={errorFeedback.title}
          supportRef={errorFeedback.supportRef}
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>{errorFeedback.message}</span>
            {errorFeedback.isRetryable ? (
              <Button
                variant="secondary"
                size="xs"
                isLoading={isFetching}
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
  if (isEmpty) {
    return (
      <div className={wrapClass}>
        <EmptyState
          icon={<Sparkles className="text-ai h-5 w-5" aria-hidden="true" />}
          title={emptyTitle}
          description={emptyDescription}
          action={emptyAction}
        />
      </div>
    );
  }
  return <>{children}</>;
}
