import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';

const SALES_SLOTS = [1, 2, 3] as const;
const ALERT_SLOTS = [1, 2, 3, 4] as const;
const OPS_SLOTS = [1, 2, 3] as const;

/**
 * Initial loading placeholder for the live dashboard overview (`DESIGN.md` §4).
 * Rendered only after `useDelayedLoading(150ms)` to avoid flashing on fast responses.
 */
export function DashboardLoadingSkeleton() {
  return (
    <div
      role="status"
      aria-busy="true"
      aria-label="Loading workspace overview"
      className="flex min-h-[620px] flex-col gap-6"
    >
      <div className="flex flex-col gap-3">
        <Skeleton className="h-4 w-32" />
        <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
          {SALES_SLOTS.map((slot) => (
            <Card
              key={`sales-skeleton-${slot}`}
              className="flex min-h-[168px] flex-col justify-between p-4"
            >
              <div>
                <div className="flex items-start justify-between gap-3">
                  <Skeleton className="h-4 w-28" />
                  <Skeleton className="h-9 w-9 shrink-0 rounded-xl" />
                </div>
                <Skeleton className="mt-2 h-8 w-32" />
                <Skeleton className="mt-1.5 h-4 w-44" />
                <Skeleton className="mt-1 h-3 w-36" />
              </div>
              <Skeleton className="mt-3 h-4 w-24" />
            </Card>
          ))}
        </div>
      </div>

      <div className="flex flex-col gap-3">
        <Skeleton className="h-4 w-28" />
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {ALERT_SLOTS.map((slot) => (
            <Card
              key={`alert-skeleton-${slot}`}
              className="flex min-h-[168px] flex-col justify-between p-4"
            >
              <div>
                <div className="flex items-start justify-between gap-3">
                  <Skeleton className="h-4 w-24" />
                  <Skeleton className="h-9 w-9 shrink-0 rounded-xl" />
                </div>
                <Skeleton className="mt-2 h-8 w-16" />
                <Skeleton className="mt-1.5 h-4 w-36" />
              </div>
              <Skeleton className="mt-3 h-4 w-24" />
            </Card>
          ))}
        </div>
      </div>

      <div className="flex flex-col gap-3">
        <Skeleton className="h-4 w-40" />
        <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
          {OPS_SLOTS.map((slot) => (
            <Card
              key={`ops-skeleton-${slot}`}
              className="flex min-h-[168px] flex-col justify-between p-4"
            >
              <div>
                <div className="flex items-start justify-between gap-3">
                  <Skeleton className="h-4 w-32" />
                  <Skeleton className="h-9 w-9 shrink-0 rounded-xl" />
                </div>
                <Skeleton className="mt-2 h-8 w-20" />
                <Skeleton className="mt-1.5 h-4 w-40" />
              </div>
              <Skeleton className="mt-3 h-4 w-24" />
            </Card>
          ))}
        </div>
      </div>
    </div>
  );
}
