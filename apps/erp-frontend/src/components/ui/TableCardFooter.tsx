import type { ReactNode } from 'react';

export interface TableCardFooterProps {
  children: ReactNode;
  className?: string;
}

/**
 * Integrated data-table card footer bar separating summary counts and
 * pagination cleanly inside a cohesive SaaS Data Card.
 */
export function TableCardFooter({
  children,
  className = '',
}: TableCardFooterProps) {
  return (
    <div
      className={`border-border bg-background/40 rounded-b-lg border-t px-4 py-3 ${className}`.trim()}
    >
      {children}
    </div>
  );
}
