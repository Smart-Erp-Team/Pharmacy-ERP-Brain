import type {
  AdjustmentTaskMode,
  CountCorrectionDirection,
} from './AdjustmentTaskSelector';

const DIRECTION_SEGMENTS = [
  { value: 'extra' as const, label: '+ Found Extra' },
  { value: 'short' as const, label: '− Missing / Short' },
];

export interface AdjustmentTaskSubControlsProps {
  readonly taskMode: AdjustmentTaskMode;
  readonly isOpeningStock: boolean;
  readonly countDirection: CountCorrectionDirection;
  readonly disabled: boolean;
  readonly onToggleOpeningStock: (checked: boolean) => void;
  readonly onSelectCountDirection: (dir: CountCorrectionDirection) => void;
}

export function AdjustmentTaskSubControls({
  taskMode,
  isOpeningStock,
  countDirection,
  disabled,
  onToggleOpeningStock,
  onSelectCountDirection,
}: AdjustmentTaskSubControlsProps) {
  if (taskMode === 'add_stock') {
    return (
      <label className="text-body-sm text-text inline-flex w-fit cursor-pointer items-center gap-2 select-none">
        <input
          type="checkbox"
          checked={isOpeningStock}
          disabled={disabled}
          onChange={(e) => onToggleOpeningStock(e.target.checked)}
          className="accent-primary focus-visible:ring-primary/30 h-4 w-4 cursor-pointer rounded-sm focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
        />
        <span>This is initial opening stock</span>
      </label>
    );
  }

  if (taskMode === 'count_correction') {
    return (
      <div
        role="group"
        aria-label="Count correction direction"
        className="bg-background border-border-strong inline-flex h-9 w-fit items-center gap-0.5 rounded-sm border p-0.5 select-none"
      >
        {DIRECTION_SEGMENTS.map((segment) => {
          const isSelected = countDirection === segment.value;
          return (
            <button
              key={segment.value}
              type="button"
              aria-pressed={isSelected}
              disabled={disabled}
              onClick={() => onSelectCountDirection(segment.value)}
              className={`text-body-sm focus-visible:ring-primary/30 h-full cursor-pointer rounded-[5px] px-3 whitespace-nowrap transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
                isSelected
                  ? 'bg-surface text-text font-semibold shadow-xs'
                  : 'text-text-secondary hover:text-text font-medium'
              }`}
            >
              {segment.label}
            </button>
          );
        })}
      </div>
    );
  }

  return null;
}
