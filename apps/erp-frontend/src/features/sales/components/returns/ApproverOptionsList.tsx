import type { NormalizedEligibleReturnApprover } from '../../../../types/api';
import { formatApproverOptionLabel } from './returnDisplay';

export interface ApproverOptionsListProps {
  listboxId: string;
  approvers: readonly NormalizedEligibleReturnApprover[];
  selectedId: string | null | undefined;
  activeIndex: number;
  onSelect: (selectedId: string | null) => void;
}

export function ApproverOptionsList({
  listboxId,
  approvers,
  selectedId,
  activeIndex,
  onSelect,
}: ApproverOptionsListProps) {
  return (
    <div
      id={listboxId}
      role="listbox"
      aria-label="Eligible approvers"
      className="border-border bg-surface absolute z-20 mt-1 max-h-56 w-full overflow-auto rounded-md border py-1 shadow-md"
    >
      <button
        type="button"
        role="option"
        aria-selected={!selectedId}
        onMouseDown={(event) => event.preventDefault()}
        onClick={() => onSelect(null)}
        className={`text-body flex w-full items-center px-3 py-2 text-left transition-colors ${
          activeIndex === 0
            ? 'bg-primary-soft text-primary font-semibold'
            : 'text-text-secondary hover:bg-background'
        }`}
      >
        None (no approver)
      </button>
      {approvers.map((approver, index) => {
        const label = formatApproverOptionLabel(approver);
        const isSelected = approver.employee_id === selectedId;
        const isFocused = activeIndex === index + 1;
        return (
          <button
            key={approver.employee_id}
            type="button"
            role="option"
            aria-selected={isSelected}
            onMouseDown={(event) => event.preventDefault()}
            onClick={() => onSelect(approver.employee_id)}
            className={`text-body flex w-full items-center px-3 py-2 text-left transition-colors ${
              isFocused || isSelected
                ? 'bg-primary-soft text-primary font-semibold'
                : 'text-text hover:bg-background'
            }`}
          >
            {label}
          </button>
        );
      })}
      {approvers.length === 0 ? (
        <p className="text-body-sm text-text-muted px-3 py-2">
          No matching approvers
        </p>
      ) : null}
    </div>
  );
}
