import { useState } from 'react';
import { ChevronDown, ChevronUp, RefreshCw, Sparkles } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useAuth } from '../../../hooks/useAuth';
import { formatBrainError } from '../../../lib/api/brainErrorFormatting';
import {
  useBrainAccess,
  useBrainHealthQuery,
  useBrainJobsQuery,
} from '../../../lib/api/useBrain';
import { canReadBrainJobs } from '../../../lib/auth/permissions';
import { AiHealthStatusBadges } from './AiHealthStatusBadges';
import { AiJobStatusList } from './AiJobStatusList';

/**
 * Admin-only collapsible AI service health & background job monitor.
 * Fires ZERO network calls until an Admin explicitly expands the card.
 */
export function AiSystemHealthCard() {
  const { currentUser } = useAuth();
  const access = useBrainAccess();
  const [isExpanded, setIsExpanded] = useState(false);
  const isAdminEligible =
    access.activeNode === 'cloud' &&
    canReadBrainJobs(access.runtime, currentUser);
  const shouldFetch = isExpanded && isAdminEligible;

  const healthQuery = useBrainHealthQuery({ enabled: shouldFetch });
  const jobsQuery = useBrainJobsQuery({ enabled: shouldFetch });

  if (!isAdminEligible) return null;

  const healthError = healthQuery.isError
    ? formatBrainError(healthQuery.error)
    : null;
  const jobsError = jobsQuery.isError
    ? formatBrainError(jobsQuery.error)
    : null;
  const Chevron = isExpanded ? ChevronUp : ChevronDown;

  return (
    <Card className="overflow-hidden">
      <div className="hover:bg-background/40 flex flex-wrap items-center justify-between gap-2 px-5 py-3.5 transition-colors duration-150">
        <button
          type="button"
          aria-expanded={isExpanded}
          onClick={() => setIsExpanded((prev) => !prev)}
          className="focus-visible:ring-primary/30 flex flex-1 cursor-pointer items-center justify-between gap-3 rounded-sm text-left focus-visible:ring-2 focus-visible:outline-none"
        >
          <span className="flex items-center gap-3">
            <span className="bg-ai-soft text-ai flex h-8 w-8 shrink-0 items-center justify-center rounded-md">
              <Sparkles
                className="h-4 w-4"
                strokeWidth={1.75}
                aria-hidden="true"
              />
            </span>
            <span>
              <span className="text-card-title text-text block">
                AI Sync &amp; Job Health
              </span>
              <span className="text-body-sm text-text-secondary block">
                Admin status check for AI connectivity and scheduled jobs.
              </span>
            </span>
          </span>
          <Chevron
            className="text-text-muted h-4 w-4 shrink-0"
            aria-hidden="true"
          />
        </button>
        {isExpanded ? (
          <Button
            variant="secondary"
            size="xs"
            isLoading={healthQuery.isFetching || jobsQuery.isFetching}
            disabled={!access.isOnline}
            onClick={() => {
              void healthQuery.refetch();
              void jobsQuery.refetch();
            }}
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
            Refresh
          </Button>
        ) : null}
      </div>

      {isExpanded ? (
        <div className="border-border flex flex-col gap-4 border-t px-5 py-4">
          {!access.isOnline && !healthQuery.data && !jobsQuery.data ? (
            <Alert variant="ai" title="Job health paused offline">
              Reconnect to Central Office to inspect AI service health.
            </Alert>
          ) : (
            <>
              {healthQuery.isPending ? (
                <Skeleton className="h-8 w-64" />
              ) : healthError ? (
                <Alert
                  variant="ai"
                  title={healthError.title}
                  supportRef={healthError.supportRef}
                >
                  {healthError.message}
                </Alert>
              ) : healthQuery.data ? (
                <AiHealthStatusBadges health={healthQuery.data} />
              ) : null}

              {jobsQuery.isPending ? (
                <div
                  role="status"
                  aria-busy="true"
                  aria-label="Loading background jobs"
                  className="flex flex-col gap-2"
                >
                  <Skeleton className="h-10 w-full" />
                  <Skeleton className="h-10 w-full" />
                </div>
              ) : jobsError ? (
                <Alert
                  variant="ai"
                  title={jobsError.title}
                  supportRef={jobsError.supportRef}
                >
                  {jobsError.message}
                </Alert>
              ) : (
                <AiJobStatusList jobs={jobsQuery.data?.items ?? []} />
              )}
            </>
          )}
        </div>
      ) : null}
    </Card>
  );
}
