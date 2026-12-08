import type { ReactNode } from 'react';

export interface UpdatingSurfaceProps {
  isUpdating: boolean;
  children: ReactNode;
  className?: string;
}

/**
 * Non-destructive refresh container for tables and lists backed by
 * `placeholderData: keepPreviousData`. Keeps existing rows or empty states
 * mounted with zero layout shift while softly dimming only when a refetch
 * exceeds the delayed-loading threshold (`DESIGN.md` §§2.2, 9).
 */
export function UpdatingSurface({
  isUpdating,
  children,
  className = '',
}: UpdatingSurfaceProps) {
  return (
    <div
      aria-busy={isUpdating || undefined}
      className={`transition-opacity duration-150 motion-reduce:transition-none ${
        isUpdating ? 'opacity-60' : 'opacity-100'
      } ${className}`.trim()}
    >
      {children}
    </div>
  );
}
