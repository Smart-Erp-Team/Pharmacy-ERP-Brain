import { useState, type KeyboardEvent } from 'react';

export interface TabsProps {
  labels: readonly string[];
  activeLabel: string;
  onChange: (label: string) => void;
  disabled?: boolean;
  className?: string;
}

/**
 * Grouped tab strip (DESIGN.md §4): ghost buttons on a subtle grouped
 * background, the selected tab is a white surface with the small shadow.
 */
export function Tabs({
  labels,
  activeLabel,
  onChange,
  disabled = false,
  className = '',
}: TabsProps) {
  const [focused, setFocused] = useState<string | null>(null);
  const tabStop = focused && labels.includes(focused) ? focused : activeLabel;
  function navigate(event: KeyboardEvent<HTMLDivElement>) {
    if (disabled || event.altKey || event.metaKey || event.ctrlKey) return;
    const tabs = Array.from(
      event.currentTarget.querySelectorAll<HTMLButtonElement>('[role="tab"]')
    );
    const current = tabs.findIndex((tab) => tab === event.target);
    if (current < 0) return;
    let next: number;
    switch (event.key) {
      case 'ArrowLeft':
        next = (current + tabs.length - 1) % tabs.length;
        break;
      case 'ArrowRight':
        next = (current + 1) % tabs.length;
        break;
      case 'Home':
        next = 0;
        break;
      case 'End':
        next = tabs.length - 1;
        break;
      default:
        return;
    }
    event.preventDefault();
    // Focus only. Enter or Space activates the tab and may replace a form.
    tabs[next]?.focus();
  }
  return (
    <div
      role="tablist"
      onKeyDown={navigate}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setFocused(null);
      }}
      className={`bg-background border-border/70 inline-flex items-center gap-1 rounded-md border p-1 select-none ${className}`.trim()}
    >
      {labels.map((label) => {
        const isActive = label === activeLabel;

        return (
          <button
            key={label}
            type="button"
            role="tab"
            disabled={disabled}
            tabIndex={label === tabStop ? 0 : -1}
            onFocus={() => setFocused(label)}
            aria-selected={isActive}
            onClick={() => {
              if (!disabled) onChange(label);
            }}
            className={`text-body focus-visible:ring-primary/40 cursor-pointer rounded-sm px-3 py-1.5 font-semibold transition-colors select-none focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
              isActive
                ? 'bg-surface text-text shadow-sm'
                : 'text-text-secondary hover:text-text'
            }`}
          >
            {label}
          </button>
        );
      })}
    </div>
  );
}
