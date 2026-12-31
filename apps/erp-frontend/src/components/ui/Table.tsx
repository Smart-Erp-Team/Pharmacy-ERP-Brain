import type { MouseEventHandler, ReactNode } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';

export type SortDirection = 'ascending' | 'descending' | 'none';

export interface TableProps {
  children: ReactNode;
  className?: string;
}

/**
 * Table shell with horizontal overflow (DESIGN.md §3.4 and §4).
 */
export function Table({ children, className = '' }: TableProps) {
  return (
    <div className="w-full overflow-x-auto">
      <table className={`w-full border-collapse ${className}`.trim()}>
        {children}
      </table>
    </div>
  );
}

export interface TableSectionProps {
  children: ReactNode;
  className?: string;
}

export function TableHeader({ children, className = '' }: TableSectionProps) {
  return (
    <thead
      className={`bg-background/70 border-border border-b ${className}`.trim()}
    >
      {children}
    </thead>
  );
}

export function TableBody({ children, className = '' }: TableSectionProps) {
  return (
    <tbody className={`[&>tr:hover]:bg-background/60 ${className}`.trim()}>
      {children}
    </tbody>
  );
}

export interface TableRowProps extends TableSectionProps {
  onClick?: MouseEventHandler<HTMLTableRowElement>;
}

export function TableRow({ children, className = '', onClick }: TableRowProps) {
  return (
    <tr
      onClick={onClick}
      className={`border-border border-b transition-colors duration-150 last:border-0 ${className}`.trim()}
    >
      {children}
    </tr>
  );
}

export interface TableHeadProps extends TableSectionProps {
  numeric?: boolean;
  alignRight?: boolean;
  sortDirection?: SortDirection;
  onSort?: () => void;
}

/**
 * Column header: uppercase micro type, optional sorting button with
 * `aria-sort` (DESIGN.md §4 and §9).
 */
export function TableHead({
  children,
  className = '',
  numeric = false,
  alignRight,
  sortDirection,
  onSort,
}: TableHeadProps) {
  const isSortable = typeof onSort === 'function';

  return (
    <th
      scope="col"
      aria-sort={sortDirection}
      className={`text-text-muted text-micro px-4 py-2.5 font-semibold tracking-wider uppercase select-none ${numeric ? 'text-right tabular-nums' : alignRight ? 'text-right' : 'text-left'} ${className}`.trim()}
    >
      {isSortable ? (
        <button
          type="button"
          onClick={onSort}
          className="hover:text-text focus-visible:ring-primary/30 inline-flex cursor-pointer items-center gap-1 rounded-sm transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none"
        >
          {children}
          {sortDirection === 'ascending' ? (
            <ArrowUp className="h-3 w-3" aria-hidden="true" />
          ) : sortDirection === 'descending' ? (
            <ArrowDown className="h-3 w-3" aria-hidden="true" />
          ) : (
            <ArrowUpDown className="h-3 w-3" aria-hidden="true" />
          )}
        </button>
      ) : (
        children
      )}
    </th>
  );
}

export interface TableCellProps extends TableSectionProps {
  printLabel?: string;
  numeric?: boolean;
  title?: string;
}

/**
 * Body cell: comfortable row breathing room, numeric columns right aligned.
 */
export function TableCell({
  printLabel,
  children,
  className = '',
  numeric = false,
  title,
}: TableCellProps) {
  return (
    <td
      data-print-label={printLabel}
      title={title}
      className={`text-text text-body-sm px-4 py-3 align-middle ${numeric ? 'text-right tabular-nums' : 'text-left'} ${className}`.trim()}
    >
      {children}
    </td>
  );
}
