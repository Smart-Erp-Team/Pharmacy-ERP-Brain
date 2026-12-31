import { CopyButton } from './CopyButton';
import type { ReactNode } from 'react';

export interface PageHeadingProps {
  eyebrow?: string;
  title: string;
  copyLabel?: string;
  description?: string;
  status?: ReactNode;
  actions?: ReactNode;
}

/**
 * Page heading pattern (DESIGN.md §3.3): title block on the left, actions on the
 * right. Order: uppercase eyebrow, title/status row, description.
 */
export function PageHeading({
  eyebrow,
  title,
  copyLabel,
  description,
  status,
  actions,
}: PageHeadingProps) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-4">
      <div className="flex min-w-0 flex-col gap-1">
        {eyebrow ? (
          <span className="text-caption text-text-muted font-medium">
            {eyebrow}
          </span>
        ) : null}
        <div className="flex flex-wrap items-center gap-2.5">
          <h1 className="text-display text-text [overflow-wrap:anywhere]">
            {title}
          </h1>
          {copyLabel && <CopyButton value={title} label={copyLabel} />}
          {status}
        </div>
        {description ? (
          <p className="text-body-sm text-text-secondary max-w-2xl">
            {description}
          </p>
        ) : null}
      </div>
      {actions ? (
        <div className="flex shrink-0 flex-wrap items-center gap-2">
          {actions}
        </div>
      ) : null}
    </div>
  );
}
