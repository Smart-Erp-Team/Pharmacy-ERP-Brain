export type EntityStatusFilter = 'active' | 'inactive' | 'all';

const STATUS_SEGMENTS: readonly {
  readonly value: EntityStatusFilter;
  readonly label: string;
}[] = [
  { value: 'active', label: 'Active' },
  { value: 'inactive', label: 'Inactive' },
  { value: 'all', label: 'All' },
];

export interface StatusFilterControlProps {
  readonly value: EntityStatusFilter;
  readonly onChange: (value: EntityStatusFilter) => void;
  readonly label?: string;
  readonly ariaLabel?: string;
  readonly className?: string;
}

/**
 * Uniform Active / Inactive / All segmented filter control (`DESIGN.md §§2.4, 4`).
 * Aligns cleanly at 36px height alongside `Input` and `Select` controls.
 */
export function StatusFilterControl({
  value,
  onChange,
  label = 'Status',
  ariaLabel = 'Status filter',
  className = '',
}: StatusFilterControlProps) {
  return (
    <div className={`flex flex-col gap-1.5 ${className}`.trim()}>
      {label ? (
        <span className="text-body-sm text-text font-semibold">{label}</span>
      ) : null}
      <div
        role="group"
        aria-label={ariaLabel}
        className="bg-background border-border-strong inline-flex h-9 items-center gap-0.5 rounded-[var(--radius-sm)] border p-0.5 select-none"
      >
        {STATUS_SEGMENTS.map((segment) => {
          const isSelected = value === segment.value;
          return (
            <button
              key={segment.value}
              type="button"
              aria-pressed={isSelected}
              onClick={() => onChange(segment.value)}
              className={`text-body-sm focus-visible:ring-primary/40 h-full cursor-pointer rounded-[4px] px-3 font-semibold whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:outline-none ${
                isSelected
                  ? 'bg-surface text-text shadow-sm'
                  : 'text-text-secondary hover:text-text'
              }`}
            >
              {segment.label}
            </button>
          );
        })}
      </div>
    </div>
  );
}
