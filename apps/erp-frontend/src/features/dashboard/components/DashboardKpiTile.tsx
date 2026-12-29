import type { ReactNode } from 'react';
import { ArrowUpRight, type LucideIcon } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge, type BadgeVariant } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';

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

const CARD_TONE_CLASSES: Record<DashboardKpiTone, string> = {
  neutral: 'border-border',
  info: 'border-info/30',
  warning: 'border-warning/40',
  danger: 'border-danger/40',
};

const ICON_TONE_CLASSES: Record<DashboardKpiTone, string> = {
  neutral: 'bg-background text-text-secondary ring-border',
  info: 'bg-info-soft text-info ring-info/20',
  warning: 'bg-warning-soft text-warning ring-warning/25',
  danger: 'bg-danger-soft text-danger ring-danger/25',
};

const VALUE_TONE_CLASSES: Record<DashboardKpiTone, string> = {
  neutral: 'text-text',
  info: 'text-text',
  warning: 'text-warning',
  danger: 'text-danger',
};

const BADGE_VARIANT_BY_TONE: Record<DashboardKpiTone, BadgeVariant> = {
  neutral: 'neutral',
  info: 'info',
  warning: 'warning',
  danger: 'danger',
};

/**
 * Reusable Dashboard KPI card (`DESIGN.md` §§2.1, 2.3, 3.3, 4).
 * Renders as a full-card `Link` when `to` is provided (without nesting buttons),
 * or as a static surface with an optional footer `action` slot (e.g. Sync Now).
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
    ? 'transition-all duration-150 group-hover:border-primary/40 group-hover:shadow-md motion-safe:group-hover:-translate-y-0.5 motion-reduce:transition-none'
    : '';

  const content = (
    <Card
      className={`flex h-full min-h-[168px] flex-col justify-between p-4 ${CARD_TONE_CLASSES[tone]} ${interactiveClasses}`.trim()}
    >
      <div>
        <div className="flex items-start justify-between gap-3">
          <span className="text-body-sm text-text-secondary font-semibold">
            {label}
          </span>
          <span
            className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-xl ring-1 ring-inset ${ICON_TONE_CLASSES[tone]}`}
          >
            <Icon className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
          </span>
        </div>

        <div className="mt-2 flex flex-wrap items-center gap-2">
          <p
            className={`text-metric font-bold tracking-tight tabular-nums ${VALUE_TONE_CLASSES[tone]}`}
          >
            {value}
          </p>
          {badgeText ? (
            <Badge variant={BADGE_VARIANT_BY_TONE[tone]}>{badgeText}</Badge>
          ) : null}
        </div>

        {helper ? (
          <p className="text-body-sm text-text-secondary mt-1.5 tabular-nums">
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
        <div className="border-border/60 text-caption text-primary mt-4 flex min-h-[38px] items-center gap-1 border-t pt-3 font-semibold">
          <span>View details</span>
          <ArrowUpRight
            className="h-3.5 w-3.5 transition-transform group-hover:translate-x-0.5 group-hover:-translate-y-0.5"
            aria-hidden="true"
          />
        </div>
      ) : null}

      {action ? (
        <div className="border-border/60 mt-4 flex min-h-[38px] items-center border-t pt-3">
          {action}
        </div>
      ) : null}
    </Card>
  );

  if (to && !action) {
    return (
      <Link
        to={to}
        className="group focus-visible:ring-primary/40 block h-full rounded-lg focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
      >
        {content}
      </Link>
    );
  }

  return content;
}
