import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';

const HERO_SLOTS = [1, 2, 3, 4] as const;

/**
 * Initial loading placeholder for the calm 4-hero-card dashboard overview.
 * Rendered only after `useDelayedLoading(150ms)` to avoid flashing on fast loads.
 */
export function DashboardLoadingSkeleton() {
  return (
    <div
      role="status"
      aria-busy="true"
      aria-label="Loading workspace overview"
      className="flex min-h-[280px] flex-col gap-5"
    >
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {HERO_SLOTS.map((slot) => (
          <Card
            key={`hero-skeleton-${slot}`}
            className="flex min-h-[168px] flex-col justify-between p-4"
          >
            <div>
              <div className="flex items-start justify-between gap-3">
                <Skeleton className="h-4 w-28" />
                <Skeleton className="h-9 w-9 shrink-0 rounded-xl" />
              </div>
              <Skeleton className="mt-2 h-8 w-32" />
              <Skeleton className="mt-1.5 h-4 w-40" />
            </div>
            <Skeleton className="mt-3 h-6 w-28 rounded-full" />
          </Card>
        ))}
      </div>
    </div>
  );
}
