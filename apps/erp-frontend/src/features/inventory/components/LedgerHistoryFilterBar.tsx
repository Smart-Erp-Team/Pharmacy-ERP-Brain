import type { ChangeEvent } from 'react';
import { ClearFiltersButton } from '../../../components/ui/ClearFiltersButton';
import { Input } from '../../../components/ui/Input';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { TableToolbar } from '../../../components/ui/TableToolbar';

export interface LedgerFilterSelectConfig {
  readonly label: string;
  readonly options: readonly SelectOption[];
  readonly value: string;
  readonly onChange: (event: ChangeEvent<HTMLSelectElement>) => void;
}

export interface LedgerFilterDateConfig {
  readonly label: string;
  readonly value: string;
  readonly min?: string;
  readonly max?: string;
  readonly onChange: (event: ChangeEvent<HTMLInputElement>) => void;
}

export interface LedgerHistoryFilterBarProps {
  readonly filterSelects: readonly LedgerFilterSelectConfig[];
  readonly filterDates: readonly LedgerFilterDateConfig[];
  readonly hasActiveFilters: boolean;
  readonly onClearFilters: () => void;
}

export function LedgerHistoryFilterBar({
  filterSelects,
  filterDates,
  hasActiveFilters,
  onClearFilters,
}: LedgerHistoryFilterBarProps) {
  return (
    <TableToolbar className="rounded-none">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2.5">
          {filterSelects.map((select) => (
            <div key={select.label} className="w-52">
              <Select
                aria-label={select.label}
                options={select.options}
                value={select.value}
                onChange={select.onChange}
              />
            </div>
          ))}
          {filterDates.map((dateField) => {
            const shortLabel = dateField.label.replace(/\s+date$/i, '');
            return (
              <div key={dateField.label} className="flex items-center gap-1.5">
                <span className="text-caption text-text-muted shrink-0 font-medium">
                  {shortLabel}
                </span>
                <div className="w-40">
                  <Input
                    type="date"
                    aria-label={dateField.label}
                    value={dateField.value}
                    min={dateField.min}
                    max={dateField.max}
                    onChange={dateField.onChange}
                  />
                </div>
              </div>
            );
          })}
        </div>
        {hasActiveFilters ? (
          <ClearFiltersButton onClick={onClearFilters} />
        ) : null}
      </div>
    </TableToolbar>
  );
}
