import {
  ArrowLeft,
  ClipboardCheck,
  PackageMinus,
  PackagePlus,
} from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import type { AdjustmentsTxnType } from '../../../types/api';
import { AdjustmentTaskSubControls } from './AdjustmentTaskSubControls';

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
        className="grid grid-cols-1 gap-3 sm:grid-cols-3"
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
              className={`focus-visible:ring-primary/30 flex cursor-pointer items-start gap-3 rounded-lg border p-3.5 text-left transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 ${
                isSelected
                  ? 'border-primary bg-primary-soft/45 text-text shadow-xs'
                  : 'border-border bg-surface text-text-secondary hover:border-border-strong hover:text-text'
              }`}
            >
              <span
                className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md ${
                  isSelected
                    ? 'bg-primary text-surface'
                    : 'bg-background text-text-secondary'
                }`}
              >
                <Icon className="h-4 w-4" aria-hidden="true" />
              </span>
              <span className="flex flex-col gap-0.5">
                <span className="text-body-sm text-text font-semibold">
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

      <AdjustmentTaskSubControls
        taskMode={taskMode}
        isOpeningStock={isOpeningStock}
        countDirection={countDirection}
        disabled={disabled}
        onToggleOpeningStock={props.onToggleOpeningStock}
        onSelectCountDirection={props.onSelectCountDirection}
      />
    </div>
  );
}
