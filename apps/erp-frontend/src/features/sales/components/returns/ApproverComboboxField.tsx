import { useCallback, useRef, useState } from 'react';
import { ChevronDown, X } from 'lucide-react';
import type { NormalizedEligibleReturnApprover } from '../../../../types/api';
import { useOutsideContainerDismiss } from '../../hooks/useSalesReturnSubmission';
import { ApproverOptionsList } from './ApproverOptionsList';
import {
  filterEligibleApprovers,
  formatApproverOptionLabel,
} from './returnDisplay';

export interface ApproverComboboxFieldProps {
  inputId: string;
  listboxId: string;
  describedBy: string;
  approvers: readonly NormalizedEligibleReturnApprover[];
  selectedLabel: string;
  value: string | null | undefined;
  disabled: boolean;
  hasError: boolean;
  onChange: (selectedId: string | null) => void;
  onBlur?: () => void;
}

export function ApproverComboboxField({
  inputId,
  listboxId,
  describedBy,
  approvers,
  selectedLabel,
  value,
  disabled,
  hasError,
  onChange,
  onBlur,
}: ApproverComboboxFieldProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const [isOpen, setIsOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);

  const filteredApprovers = filterEligibleApprovers(
    approvers,
    query,
    isOpen,
    selectedLabel
  );
  const handleDismiss = useCallback(() => {
    setIsOpen(false);
    setQuery(selectedLabel);
  }, [selectedLabel]);
  useOutsideContainerDismiss(containerRef, isOpen, handleDismiss);

  const selectValue = (selectedId: string | null) => {
    const chosen = approvers.find((item) => item.employee_id === selectedId);
    setQuery(chosen ? formatApproverOptionLabel(chosen) : '');
    setIsOpen(false);
    onChange(selectedId ?? null);
    onBlur?.();
  };

  const optionIds = [null, ...filteredApprovers.map((a) => a.employee_id)];
  const handleKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Escape' && isOpen) {
      event.preventDefault();
      event.stopPropagation();
      handleDismiss();
    } else if (event.key === 'Tab' && isOpen) {
      handleDismiss();
      onBlur?.();
    } else if (event.key === 'ArrowDown') {
      event.preventDefault();
      setActiveIndex((p) =>
        !isOpen ? 0 : Math.min(p + 1, optionIds.length - 1)
      );
      if (!isOpen) setIsOpen(true);
    } else if (event.key === 'ArrowUp' && isOpen) {
      event.preventDefault();
      setActiveIndex((p) => Math.max(p - 1, 0));
    } else if (event.key === 'Enter' && isOpen) {
      event.preventDefault();
      selectValue(optionIds[activeIndex] ?? null);
    }
  };

  const openDropdown = () => {
    setQuery(selectedLabel);
    setIsOpen(true);
    setActiveIndex(0);
  };
  const borderClass = hasError ? 'border-danger' : 'border-border-strong';
  const inputClass = `bg-surface text-body text-text placeholder:text-text-muted focus:border-primary focus:ring-primary/25 disabled:bg-background disabled:text-text-muted h-9 w-full rounded-sm border pr-14 pl-3 transition-colors focus:ring-2 focus:outline-none disabled:cursor-not-allowed ${borderClass}`;

  return (
    <div ref={containerRef} className="relative">
      <input
        id={inputId}
        type="text"
        role="combobox"
        aria-expanded={isOpen}
        aria-controls={listboxId}
        aria-autocomplete="list"
        aria-invalid={hasError ? true : undefined}
        aria-describedby={describedBy}
        placeholder="Search eligible approvers..."
        disabled={disabled}
        value={isOpen ? query : selectedLabel}
        onFocus={openDropdown}
        onBlur={(event) => {
          const nextTarget = event.relatedTarget;
          if (
            nextTarget instanceof Node &&
            containerRef.current?.contains(nextTarget)
          )
            return;
          handleDismiss();
          onBlur?.();
        }}
        onClick={() => !isOpen && openDropdown()}
        onChange={(event) => {
          setQuery(event.target.value);
          setIsOpen(true);
          setActiveIndex(0);
        }}
        onKeyDown={handleKeyDown}
        className={inputClass}
      />
      <div className="absolute top-1/2 right-2 flex -translate-y-1/2 items-center gap-1">
        {value && !disabled && (
          <button
            type="button"
            aria-label="Clear approver"
            title="Clear approver"
            onMouseDown={(event) => event.preventDefault()}
            onClick={() => selectValue(null)}
            className="text-text-muted hover:text-text focus-visible:ring-primary/40 cursor-pointer rounded-sm p-0.5 focus-visible:ring-2 focus-visible:outline-none"
          >
            <X className="h-3.5 w-3.5" aria-hidden="true" />
          </button>
        )}
        <ChevronDown
          className="text-text-muted pointer-events-none h-4 w-4"
          aria-hidden="true"
        />
      </div>
      {isOpen && (
        <ApproverOptionsList
          listboxId={listboxId}
          approvers={filteredApprovers}
          selectedId={value}
          activeIndex={activeIndex}
          onSelect={selectValue}
        />
      )}
    </div>
  );
}
