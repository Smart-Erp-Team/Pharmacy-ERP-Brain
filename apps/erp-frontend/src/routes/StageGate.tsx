import { ApiClientError } from '../lib/api/client';
import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../lib/api/errorFormatting';
import { StageStatusPage } from '../features/errors/pages/StageStatusPage';
import { useDelayedLoading } from '../hooks/useDelayedLoading';
import type { ReactNode } from 'react';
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
  const showPending = useDelayedLoading(isPending);

  if (isPending) {
    return showPending ? (
      <StageStatusPage pending />
    ) : (
      <div role="status" aria-busy="true" className="min-h-[320px]">
        <span className="sr-only">Checking server capabilities...</span>
      </div>
    );
  }

  if (!isError && data && data.stage >= minStage) {
    return <>{children}</>;
  }

  const isStageTooLow = !isError && data !== undefined && data.stage < minStage;
  const feature = import.meta.env.DEV ? `Stage ${minStage}` : 'Feature';
  const alertTitle = isStageTooLow
    ? `${feature} is not active on this server`
    : `Unable to verify ${feature.toLowerCase()} availability`;
  const recoveryMessage =
    'Server capabilities could not be retrieved. Retry once the connection is restored.';
  const alertMessage = isStageTooLow
    ? import.meta.env.DEV
      ? `The connected server currently reports Stage ${data.stage} (${data.runtime_mode} runtime). This screen requires Stage ${minStage} or higher.`
      : 'This screen is unavailable on the connected server.'
    : error instanceof ApiClientError
      ? formatApiErrorMessage(error, recoveryMessage)
      : import.meta.env.DEV && error instanceof Error && error.message.trim()
        ? error.message
        : recoveryMessage;

  return (
    <StageStatusPage
      pending={false}
      minStage={minStage}
      isStageTooLow={isStageTooLow}
      homePath={homePath}
      alertTitle={alertTitle}
      supportRef={getServerSupportTraceId(error)}
      alertMessage={
        !import.meta.env.DEV && /\bstage\s*\d+/i.test(alertMessage)
          ? recoveryMessage
          : alertMessage
      }
      isFetching={isFetching}
      onRetry={() => {
        void refetch();
      }}
    />
  );
}
