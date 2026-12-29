import {
  ArrowLeft,
  ClipboardCheck,
  PackageMinus,
  PackagePlus,
} from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import type { AdjustmentsTxnType } from '../../../types/api';

export type AdjustmentTaskMode = 'add_stock' | 'count_correction' | 'write_off';
export type CountCorrectionDirection = 'extra' | 'short';

export interface AdjustmentTaskSelectorProps {
  readonly transactionType: AdjustmentsTxnType;
  readonly taskMode: AdjustmentTaskMode;
  readonly isOpeningStock: boolean;
  readonly countDirection: CountCorrectionDirection;
  readonly disabled: boolean;
  readonly onSelectTask: (mode: AdjustmentTaskMode) => void;
  readonly onToggleOpeningStock: (checked: boolean) => void;
  readonly onSelectCountDirection: (dir: CountCorrectionDirection) => void;
  readonly onExitReversal: () => void;
}

const TASK_CARDS = [
  {
    mode: 'add_stock' as const,
    title: 'Add Stock',
    description: 'Record new or opening quantities on your shelf.',
    icon: PackagePlus,
  },
  {
    mode: 'count_correction' as const,
    title: 'Count Correction',
    description: 'Fix a difference found during a shelf count.',
    icon: ClipboardCheck,
  },
  {
    mode: 'write_off' as const,
    title: 'Write Off',
    description: 'Remove expired, damaged, or lost stock.',
    icon: PackageMinus,
  },
];

const DIRECTION_SEGMENTS = [
  { value: 'extra' as const, label: '+ Found Extra' },
  { value: 'short' as const, label: '− Missing / Short' },
];

export function AdjustmentTaskSelector(props: AdjustmentTaskSelectorProps) {
  const {
    transactionType,
    taskMode,
    isOpeningStock,
    countDirection,
    disabled,
  } = props;

  if (transactionType === 'REVERSAL') {
    return (
      <Alert variant="info" title="Undo a previous stock entry">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>
            Confirm the entry below to reverse its stock change cleanly.
          </span>
          <Button
            type="button"
            variant="secondary"
            size="sm"
            disabled={disabled}
            leadingIcon={
              <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
            }
            onClick={props.onExitReversal}
          >
            Back to adjustments
          </Button>
        </div>
      </Alert>
    );
  }

  return (
    <div className="flex flex-col gap-3">
      <div
        role="radiogroup"
        aria-label="What would you like to do?"
        className="grid grid-cols-1 gap-2.5 sm:grid-cols-3"
      >
        {TASK_CARDS.map(({ mode, title, description, icon: Icon }) => {
          const isSelected = taskMode === mode;
          return (
            <button
              key={mode}
              type="button"
              role="radio"
              aria-checked={isSelected}
              disabled={disabled}
              onClick={() => props.onSelectTask(mode)}
              className={`focus-visible:ring-primary/40 flex cursor-pointer items-start gap-2.5 rounded-md border p-3 text-left transition-colors focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
                isSelected
                  ? 'border-primary bg-primary-soft/50 text-text shadow-xs'
                  : 'border-border bg-surface text-text-secondary hover:border-border-strong hover:text-text'
              }`}
            >
              <span
                className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg ${
                  isSelected
                    ? 'bg-primary text-surface'
                    : 'bg-background text-text-secondary'
                }`}
              >
                <Icon className="h-4 w-4" aria-hidden="true" />
              </span>
              <span className="flex flex-col gap-0.5">
                <span className="text-body text-text font-semibold">
                  {title}
                </span>
                <span className="text-caption text-text-secondary">
                  {description}
                </span>
              </span>
            </button>
          );
        })}
      </div>

      {taskMode === 'add_stock' ? (
        <label className="text-body-sm text-text inline-flex w-fit cursor-pointer items-center gap-2 select-none">
          <input
            type="checkbox"
            checked={isOpeningStock}
            disabled={disabled}
            onChange={(event) =>
              props.onToggleOpeningStock(event.target.checked)
            }
            className="accent-primary focus-visible:ring-primary/40 h-4 w-4 cursor-pointer rounded-sm focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:outline-none"
          />
          <span>This is initial opening stock</span>
        </label>
      ) : null}

      {taskMode === 'count_correction' ? (
        <div
          role="group"
          aria-label="Count correction direction"
          className="bg-background border-border-strong inline-flex h-9 w-fit items-center gap-0.5 rounded-[var(--radius-sm)] border p-0.5 select-none"
        >
          {DIRECTION_SEGMENTS.map((segment) => {
            const isSelected = countDirection === segment.value;
            return (
              <button
                key={segment.value}
                type="button"
                aria-pressed={isSelected}
                disabled={disabled}
                onClick={() => props.onSelectCountDirection(segment.value)}
                className={`text-body-sm focus-visible:ring-primary/40 h-full cursor-pointer rounded-[4px] px-3 font-semibold whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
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
      ) : null}
    </div>
  );
}
