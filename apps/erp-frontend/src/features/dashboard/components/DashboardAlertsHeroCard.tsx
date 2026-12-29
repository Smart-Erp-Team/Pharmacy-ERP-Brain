import type { LucideIcon } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Card } from '../../../components/ui/Card';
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
  warning: 'border-warning/35 bg-warning-soft text-warning',
  danger: 'border-danger/35 bg-danger-soft text-danger',
};

const ICON_TONE_CLASSES: Readonly<Record<AlertHeroTone, string>> = {
  neutral: 'bg-background text-text-secondary ring-border',
  warning: 'bg-warning-soft text-warning ring-warning/25',
  danger: 'bg-danger-soft text-danger ring-danger/25',
};

const CARD_TONE_CLASSES: Readonly<Record<AlertHeroTone, string>> = {
  neutral: 'border-border',
  warning: 'border-warning/40',
  danger: 'border-danger/40',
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
 * Hero summary card grouping 2 related inventory/expiry alert counts as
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
    <Card
      className={`flex h-full min-h-[168px] flex-col justify-between p-4 ${CARD_TONE_CLASSES[cardTone]}`}
    >
      <div>
        <div className="flex items-start justify-between gap-3">
          <span className="text-body-sm text-text-secondary font-semibold">
            {label}
          </span>
          <span
            className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-xl ring-1 ring-inset ${ICON_TONE_CLASSES[cardTone]}`}
          >
            <Icon className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
          </span>
        </div>

        <p
          className={`text-metric mt-2 font-bold tracking-tight tabular-nums ${
            cardTone === 'danger'
              ? 'text-danger'
              : cardTone === 'warning'
                ? 'text-warning'
                : 'text-text'
          }`}
        >
          {formatDashboardCount(totalCount)}
        </p>

        <p className="text-body-sm text-text-secondary mt-1">{subtitle}</p>
      </div>

      <div className="border-border/60 mt-4 flex min-h-[38px] flex-wrap items-center gap-2 border-t pt-3">
        {pills.map((pill) => {
          const effectiveTone: AlertHeroTone =
            pill.count > 0 ? pill.tone : 'neutral';
          const content = (
            <>
              <span className="font-bold tabular-nums">
                {formatDashboardCount(pill.count)}
              </span>
              <span>{pill.label}</span>
            </>
          );
          const className = `inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-caption font-semibold transition-colors ${PILL_CLASSES[effectiveTone]}`;

          if (pill.to) {
            return (
              <Link
                key={pill.label}
                to={pill.to}
                className={`${className} hover:border-primary/50 focus-visible:ring-primary/40 focus-visible:ring-2 focus-visible:outline-none`}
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
    </Card>
  );
}
