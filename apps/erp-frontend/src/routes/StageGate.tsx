import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Card, CardHeader } from '../components/ui/Card';
import { Skeleton } from '../components/ui/Skeleton';
import { useCapabilitiesQuery } from '../lib/auth/capabilities';
import type { ErpStage } from '../types/api';
import { PATHS } from './paths';

export interface StageGateProps {
  readonly minStage?: ErpStage;
  readonly homePath?: string;
  readonly children: ReactNode;
}

/**
 * Stage gate (`STRUCTURE.md`: `routes/StageGate.tsx`): verifies the active
 * server supports the required ERP stage via `GET /api/v1/canonical/capabilities`.
 * Renders an accessible loading skeleton while pending and a dedicated stage
 * unavailability card (never 403 Forbidden) when the server is below `minStage`
 * or capabilities cannot be fetched.
 */
export function StageGate({
  minStage = 2,
  homePath = PATHS.HOME,
  children,
}: StageGateProps) {
  const { data, isPending, isError, error, isFetching, refetch } =
    useCapabilitiesQuery();

  if (isPending) {
    return (
      <div
        role="status"
        aria-live="polite"
        data-testid="stage-gate-loading"
        className="flex min-h-[50vh] items-center justify-center p-6"
      >
        <Card className="w-full max-w-lg">
          <div className="flex flex-col gap-4 p-6">
            <p className="text-body text-text-secondary font-medium">
              Checking server capabilities...
            </p>
            <Skeleton className="h-5 w-2/3" />
            <Skeleton className="h-16 w-full" />
            <div className="flex justify-end gap-2">
              <Skeleton className="h-9 w-24" />
              <Skeleton className="h-9 w-28" />
            </div>
          </div>
        </Card>
      </div>
    );
  }

  if (!isError && data && data.stage >= minStage) {
    return <>{children}</>;
  }

  const isStageTooLow = !isError && data !== undefined && data.stage < minStage;
  const alertTitle = isStageTooLow
    ? `Stage ${minStage} is not active on this server`
    : `Unable to verify Stage ${minStage} availability`;

  const alertMessage = isStageTooLow
    ? `The connected server currently reports Stage ${data.stage} (${data.runtime_mode} runtime). This screen requires Stage ${minStage} or higher.`
    : error instanceof Error && error.message.trim().length > 0
      ? error.message
      : 'Server capabilities could not be retrieved. Retry once the connection is restored.';

  return (
    <div
      data-testid="stage-gate-unavailable"
      className="flex min-h-[50vh] items-center justify-center p-6"
    >
      <Card className="w-full max-w-lg">
        <CardHeader
          title={`Stage ${minStage} unavailable`}
          description="This feature requires capabilities that are not currently available on the connected server."
        />
        <div className="flex flex-col gap-4 p-5">
          <Alert
            variant={isStageTooLow ? 'warning' : 'danger'}
            title={alertTitle}
          >
            {alertMessage}
          </Alert>
          <div className="flex flex-wrap items-center justify-end gap-2">
            <Link
              to={homePath}
              className="border-border-strong bg-surface text-body text-text hover:bg-background focus-visible:ring-primary/40 inline-flex min-h-9 items-center justify-center rounded-sm border px-3.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
            >
              Back to overview
            </Link>
            <Button
              variant="primary"
              isLoading={isFetching}
              onClick={() => {
                void refetch();
              }}
            >
              Retry
            </Button>
          </div>
        </div>
      </Card>
    </div>
  );
}
