import { useState, type KeyboardEvent } from 'react';

export type TabsVariant = 'underline' | 'segmented';

export interface TabsProps {
  labels: readonly string[];
  activeLabel: string;
  onChange: (label: string) => void;
  variant?: TabsVariant;
  disabled?: boolean;
  className?: string;
}

/**
 * Tab navigation strip supporting full-width `underline` tabs for primary page
 * and detail views, and compact `segmented` pills for local sub-filters.
 */
export function Tabs({
  labels,
  activeLabel,
  onChange,
  variant = 'segmented',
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

  const isUnderline = variant === 'underline';
  const containerClasses = isUnderline
    ? `border-border scrollbar-none flex w-full items-center gap-6 overflow-x-auto border-b select-none ${className}`.trim()
    : `bg-background border-border inline-flex items-center gap-0.5 rounded-md border p-1 select-none ${className}`.trim();

  return (
    <div
      role="tablist"
      onKeyDown={navigate}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setFocused(null);
      }}
      className={containerClasses}
    >
      {labels.map((label) => {
        const isActive = label === activeLabel;
        const buttonClasses = isUnderline
          ? `text-body focus-visible:ring-primary/30 relative -mb-px shrink-0 cursor-pointer border-b-2 px-1 py-2.5 whitespace-nowrap transition-colors duration-150 select-none focus-visible:rounded-xs focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-55 ${
              isActive
                ? 'border-primary text-primary font-semibold'
                : 'text-text-secondary hover:border-border-strong hover:text-text border-transparent font-medium'
            }`
          : `text-body-sm focus-visible:ring-primary/30 cursor-pointer rounded-sm px-3 py-1.5 whitespace-nowrap transition-colors duration-150 select-none focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-55 ${
              isActive
                ? 'bg-surface text-text font-semibold shadow-xs'
                : 'text-text-secondary hover:text-text font-medium'
            }`;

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
            className={buttonClasses}
          >
            {label}
          </button>
        );
      })}
    </div>
  );
}
