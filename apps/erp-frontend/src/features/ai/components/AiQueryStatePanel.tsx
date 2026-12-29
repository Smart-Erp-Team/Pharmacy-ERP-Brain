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
  readonly children: ReactNode;
}

/**
 * Shared offline / loading / error-with-retry / empty state shell for AI
 * Audit list panels.
 */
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
  children,
}: AiQueryStatePanelProps) {
  if (isOffline) {
    return (
      <Alert variant="ai" title={offlineTitle}>
        {offlineMessage}
      </Alert>
    );
  }
  if (isPending) {
    return (
      <div
        role="status"
        aria-busy="true"
        aria-label={loadingLabel}
        className="flex flex-col gap-2.5"
      >
        <Skeleton className="h-20 w-full" />
        <Skeleton className="h-20 w-full" />
        <Skeleton className="h-20 w-full" />
      </div>
    );
  }
  if (errorFeedback) {
    return (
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
    );
  }
  if (isEmpty) {
    return (
      <EmptyState
        icon={<Sparkles className="text-ai h-5 w-5" aria-hidden="true" />}
        title={emptyTitle}
        description={emptyDescription}
        action={emptyAction}
      />
    );
  }
  return <>{children}</>;
}
