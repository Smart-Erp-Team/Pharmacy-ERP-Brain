import type { LucideIcon } from 'lucide-react';
import { Link } from 'react-router-dom';
import { formatDashboardCount } from './dashboardFormatters';

export type AlertHeroTone = 'neutral' | 'warning' | 'danger';

export interface AlertHeroPill {
  readonly label: string;
  readonly count: number;
  readonly tone: AlertHeroTone;
  readonly to?: string;
}

export interface DashboardAlertsHeroCardProps {
  readonly label: string;
  readonly subtitle: string;
  readonly icon: LucideIcon;
  readonly pills: readonly [AlertHeroPill, AlertHeroPill];
}

const PILL_CLASSES: Readonly<Record<AlertHeroTone, string>> = {
  neutral: 'border-border bg-background text-text-secondary',
  warning: 'border-warning/25 bg-warning-soft text-warning',
  danger: 'border-danger/25 bg-danger-soft text-danger',
};

const ICON_TONE_CLASSES: Readonly<Record<AlertHeroTone, string>> = {
  neutral: 'bg-background text-text-secondary',
  warning: 'bg-warning-soft text-warning',
  danger: 'bg-danger-soft text-danger',
};

function resolveCardTone(pills: readonly AlertHeroPill[]): AlertHeroTone {
  if (pills.some((pill) => pill.count > 0 && pill.tone === 'danger')) {
    return 'danger';
  }
  if (pills.some((pill) => pill.count > 0 && pill.tone === 'warning')) {
    return 'warning';
  }
  return 'neutral';
}

/**
 * Executive Calm SaaS KPI card grouping 2 related stock/expiry alert counts as
 * clickable filter pills (`LOW_STOCK`/`OUT_OF_STOCK` or `NEAR_EXPIRY`/`EXPIRED`).
 */
export function DashboardAlertsHeroCard({
  label,
  subtitle,
  icon: Icon,
  pills,
}: DashboardAlertsHeroCardProps) {
  const cardTone = resolveCardTone(pills);
  const totalCount = pills.reduce(
    (sum, pill) => sum + (Number.isFinite(pill.count) ? pill.count : 0),
    0
  );

  return (
    <section className="bg-surface border-border hover:border-border-strong flex h-full min-h-[180px] flex-col justify-between rounded-lg border p-5 shadow-xs transition-colors duration-150">
      <div>
        <div className="flex items-center justify-between gap-3">
          <span className="text-body-sm text-text-secondary font-medium">
            {label}
          </span>
          <span
            className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-md ${ICON_TONE_CLASSES[cardTone]}`}
          >
            <Icon className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
          </span>
        </div>

        <p className="text-metric text-text mt-3 tracking-tight tabular-nums">
          {formatDashboardCount(totalCount)}
        </p>

        <p className="text-body-sm text-text-secondary mt-1.5">{subtitle}</p>
      </div>

      <div className="border-border/80 mt-4 flex min-h-[34px] flex-wrap items-center gap-2 border-t pt-3">
        {pills.map((pill) => {
          const effectiveTone: AlertHeroTone =
            pill.count > 0 ? pill.tone : 'neutral';
          const content = (
            <>
              <span className="font-semibold tabular-nums">
                {formatDashboardCount(pill.count)}
              </span>
              <span>{pill.label}</span>
            </>
          );
          const className = `inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-caption font-medium transition-colors duration-150 ${PILL_CLASSES[effectiveTone]}`;

          if (pill.to) {
            return (
              <Link
                key={pill.label}
                to={pill.to}
                className={`${className} hover:border-border-strong focus-visible:ring-primary/30 focus-visible:ring-2 focus-visible:outline-none`}
              >
                {content}
              </Link>
            );
          }

          return (
            <span key={pill.label} className={className}>
              {content}
            </span>
          );
        })}
      </div>
    </section>
  );
}
