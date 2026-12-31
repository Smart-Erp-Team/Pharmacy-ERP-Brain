import type { ReactNode } from 'react';

export interface TableToolbarProps {
  search?: ReactNode;
  filters?: ReactNode;
  secondaryRow?: ReactNode;
  children?: ReactNode;
  className?: string;
}

/**
 * Integrated data-table card toolbar header: search on the left, compact inline
 * filters aligned on a single horizontal row on the right, wrapping gracefully.
 */
export function TableToolbar({
  search,
  filters,
  secondaryRow,
  children,
  className = '',
}: TableToolbarProps) {
  return (
    <div
      className={`border-border bg-surface flex flex-col gap-2.5 rounded-t-lg border-b px-4 py-3 ${className}`.trim()}
    >
      {children ?? (
        <div className="flex flex-wrap items-center justify-between gap-3">
          {search ? (
            <div className="min-w-[220px] flex-1 sm:max-w-sm">{search}</div>
          ) : null}
          {filters ? (
            <div className="flex flex-wrap items-center gap-2.5">{filters}</div>
          ) : null}
        </div>
      )}
      {secondaryRow ? (
        <div className="flex flex-wrap items-center justify-between gap-2">
          {secondaryRow}
        </div>
      ) : null}
    </div>
  );
}
