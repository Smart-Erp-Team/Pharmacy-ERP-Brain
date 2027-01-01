import type { ReactNode } from 'react';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { TableToolbar } from '../../../components/ui/TableToolbar';

export interface AiListToolbarProps {
  readonly filterLabel: string;
  readonly filterValue: string;
  readonly filterOptions: readonly SelectOption[];
  readonly onFilterChange: (value: string) => void;
  readonly toolbarStart?: ReactNode;
  readonly branchFilter?: ReactNode;
  readonly secondaryNote?: ReactNode;
}

/** Shared SaaS Data Card toolbar for AI alerts and approvals lists. */
export function AiListToolbar({
  filterLabel,
  filterValue,
  filterOptions,
  onFilterChange,
  toolbarStart,
  branchFilter,
  secondaryNote,
}: AiListToolbarProps) {
  return (
    <TableToolbar secondaryRow={secondaryNote}>
      <div className="flex flex-wrap items-end justify-between gap-3">
        {toolbarStart ? <div className="shrink-0">{toolbarStart}</div> : null}
        <div className="flex flex-1 flex-wrap items-end gap-3">
          <div className="w-full sm:w-52">
            <Select
              label={filterLabel}
              value={filterValue}
              options={filterOptions}
              onChange={(event) => onFilterChange(event.target.value)}
            />
          </div>
          {branchFilter}
        </div>
      </div>
    </TableToolbar>
  );
}
