import { Calendar } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import {
  SALES_DATE_PRESET_OPTIONS,
  type SalesDatePresetId,
} from './salesDatePresets';

export interface SalesDatePresetBarProps {
  activePreset: SalesDatePresetId;
  onSelectPreset: (preset: SalesDatePresetId) => void;
  disabled?: boolean;
}

export function SalesDatePresetBar({
  activePreset,
  onSelectPreset,
  disabled = false,
}: SalesDatePresetBarProps) {
  return (
    <div className="flex flex-wrap items-center gap-2">
      <span className="text-caption text-text-muted inline-flex items-center gap-1.5 font-medium">
        <Calendar className="h-3.5 w-3.5" aria-hidden="true" />
        Date range
      </span>
      <div
        role="group"
        aria-label="Quick date range presets"
        className="border-border bg-background inline-flex flex-wrap items-center gap-0.5 rounded-md border p-0.5"
      >
        {SALES_DATE_PRESET_OPTIONS.map((option) => {
          const isActive = activePreset === option.id;
          return (
            <Button
              key={option.id}
              variant="ghost"
              size="xs"
              aria-pressed={isActive}
              disabled={disabled}
              className={
                isActive
                  ? 'border-border bg-surface text-text hover:bg-surface border shadow-xs transition-colors duration-150'
                  : 'text-text-secondary hover:text-text transition-colors duration-150'
              }
              onClick={() => onSelectPreset(option.id)}
            >
              {option.label}
            </Button>
          );
        })}
      </div>
    </div>
  );
}
