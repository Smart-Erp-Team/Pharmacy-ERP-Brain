import type { ReactNode } from 'react';
import { ArrowUpRight, type LucideIcon } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge, type BadgeVariant } from '../../../components/ui/Badge';

export type DashboardKpiTone = 'neutral' | 'info' | 'warning' | 'danger';

export interface DashboardKpiTileProps {
  readonly label: string;
  readonly value: string;
  readonly icon: LucideIcon;
  readonly tone?: DashboardKpiTone;
  readonly badgeText?: string;
  readonly helper?: string;
  readonly secondaryHelper?: string;
  readonly to?: string;
  readonly action?: ReactNode;
}

const ICON_TONE_CLASSES: Readonly<Record<DashboardKpiTone, string>> = {
  neutral: 'bg-background text-text-secondary',
  info: 'bg-primary-soft text-primary',
  warning: 'bg-warning-soft text-warning',
  danger: 'bg-danger-soft text-danger',
};

const VALUE_TONE_CLASSES: Readonly<Record<DashboardKpiTone, string>> = {
  neutral: 'text-text',
  info: 'text-text',
  warning: 'text-text',
  danger: 'text-danger',
};

const BADGE_VARIANT_BY_TONE: Readonly<Record<DashboardKpiTone, BadgeVariant>> =
  {
    neutral: 'neutral',
    info: 'info',
    warning: 'warning',
    danger: 'danger',
  };

/**
 * Executive Calm SaaS KPI card with semantic icon well, bold `text-metric`
 * tabular value, calm secondary metadata, and subtle footer link.
 */
export function DashboardKpiTile({
  label,
  value,
  icon: Icon,
  tone = 'neutral',
  badgeText,
  helper,
  secondaryHelper,
  to,
  action,
}: DashboardKpiTileProps) {
  const interactiveClasses = to
    ? 'group-hover:border-border-strong'
    : 'hover:border-border-strong';

  const content = (
    <section
      className={`bg-surface border-border flex h-full min-h-[180px] flex-col justify-between rounded-lg border p-5 shadow-xs transition-colors duration-150 ${interactiveClasses}`}
    >
      <div>
        <div className="flex items-center justify-between gap-3">
          <span className="text-body-sm text-text-secondary font-medium">
            {label}
          </span>
          <span
            className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-md ${ICON_TONE_CLASSES[tone]}`}
          >
            <Icon className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
          </span>
        </div>

        <div className="mt-3 flex flex-wrap items-center gap-2">
          <p
            className={`text-metric tracking-tight tabular-nums ${VALUE_TONE_CLASSES[tone]}`}
          >
            {value}
          </p>
          {badgeText ? (
            <Badge variant={BADGE_VARIANT_BY_TONE[tone]}>{badgeText}</Badge>
          ) : null}
        </div>

        {helper ? (
          <p className="text-body-sm text-text-secondary mt-1.5 font-medium tabular-nums">
            {helper}
          </p>
        ) : null}
        {secondaryHelper ? (
          <p className="text-caption text-text-muted mt-1 tabular-nums">
            {secondaryHelper}
          </p>
        ) : null}
      </div>

      {to && !action ? (
        <div className="border-border/80 text-caption text-text-secondary group-hover:text-primary mt-4 flex min-h-[34px] items-center justify-between border-t pt-3 font-medium transition-colors duration-150">
          <span>View details</span>
          <ArrowUpRight
            className="h-3.5 w-3.5 transition-transform duration-150 group-hover:translate-x-0.5 group-hover:-translate-y-0.5"
            aria-hidden="true"
          />
        </div>
      ) : null}

      {action ? (
        <div className="border-border/80 mt-4 flex min-h-[34px] items-center border-t pt-3">
          {action}
        </div>
      ) : null}
    </section>
  );

  if (to && !action) {
    return (
      <Link
        to={to}
        className="group focus-visible:ring-primary/30 block h-full rounded-lg focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
      >
        {content}
      </Link>
    );
  }

  return content;
}
