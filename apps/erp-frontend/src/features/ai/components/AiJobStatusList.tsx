import { Badge } from '../../../components/ui/Badge';
import type { BrainJobStatus } from '../../../lib/api/brainSchemas';
import {
  formatLocalTimestamp,
  getBrainJobDisplayLabel,
  getBrainJobStatusMeta,
} from '../../../lib/formatters/brainLabels';

export interface AiJobStatusListProps {
  readonly jobs: readonly BrainJobStatus[];
}

/**
 * Renders the 0..8 Brain background jobs with plain-language labels,
 * `PARTIAL` warning badges, consecutive failure counts, and local timestamps.
 */
export function AiJobStatusList({ jobs }: AiJobStatusListProps) {
  if (jobs.length === 0) {
    return (
      <p className="text-body-sm text-text-secondary border-border bg-background/50 rounded-md border px-4 py-3">
        No background jobs have run yet.
      </p>
    );
  }

  return (
    <ul className="divide-border border-border divide-y overflow-hidden rounded-md border">
      {jobs.map((job) => {
        const statusMeta = getBrainJobStatusMeta(job.last_status);
        const lastRunAt = formatLocalTimestamp(
          job.last_finished_at ?? job.last_started_at,
          'Not run yet'
        );
        return (
          <li
            key={job.job}
            className="hover:bg-background/50 flex flex-wrap items-center justify-between gap-2 px-4 py-3 transition-colors duration-150"
          >
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-body-sm text-text font-medium">
                {getBrainJobDisplayLabel(job.job)}
              </span>
              <Badge variant={statusMeta.variant} dot>
                {statusMeta.label}
              </Badge>
              {job.last_error_code === 'PARTIAL' ? (
                <Badge variant="warning">Completed with warnings</Badge>
              ) : null}
              {job.consecutive_failures > 0 ? (
                <Badge variant="danger">
                  {job.consecutive_failures} consecutive{' '}
                  {job.consecutive_failures === 1 ? 'failure' : 'failures'}
                </Badge>
              ) : null}
            </div>
            <span className="text-caption text-text-muted tabular-nums">
              Last run: {lastRunAt}
            </span>
          </li>
        );
      })}
    </ul>
  );
}
