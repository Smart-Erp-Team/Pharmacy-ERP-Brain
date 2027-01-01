import type { ReactNode } from 'react';
import { Inbox } from 'lucide-react';

export interface EmptyStateProps {
  title: string;
  description?: string;
  icon?: ReactNode;
  action?: ReactNode;
}

/**
 * Empty state (DESIGN.md §4): a centered icon, a title, a helper line and an
 * optional recovery action.
 */
export function EmptyState({
  title,
  description,
  icon,
  action,
}: EmptyStateProps) {
  return (
    <div className="flex flex-col items-center justify-center gap-2 px-6 py-12 text-center">
      <span className="bg-background text-text-muted border-border flex h-11 w-11 items-center justify-center rounded-lg border shadow-xs">
        {icon ?? <Inbox className="h-5 w-5" aria-hidden="true" />}
      </span>
      <p className="text-card-title text-text mt-1">{title}</p>
      {description ? (
        <p className="text-body-sm text-text-secondary max-w-sm">
          {description}
        </p>
      ) : null}
      {action ? <div className="mt-2.5">{action}</div> : null}
    </div>
  );
}
