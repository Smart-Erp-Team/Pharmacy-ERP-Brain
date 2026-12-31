import { Card } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';

const HERO_SLOTS = [1, 2, 3, 4] as const;

/**
 * Initial loading placeholder for the calm 4-hero-card dashboard overview.
 * Matches `DashboardKpiTile` and `DashboardAlertsHeroCard` (`min-h-[180px]`, `p-5`)
 * for zero layout shift.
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
            className="flex min-h-[180px] flex-col justify-between p-5"
          >
            <div>
              <div className="flex items-center justify-between gap-3">
                <Skeleton className="h-4 w-28" />
                <Skeleton className="h-9 w-9 shrink-0 rounded-md" />
              </div>
              <Skeleton className="mt-3 h-8 w-36" />
              <Skeleton className="mt-2 h-4 w-40" />
            </div>
            <div className="border-border/80 mt-4 border-t pt-3">
              <Skeleton className="h-5 w-28 rounded-full" />
            </div>
          </Card>
        ))}
      </div>
    </div>
  );
}
