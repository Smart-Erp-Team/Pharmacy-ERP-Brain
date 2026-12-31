import { Check } from 'lucide-react';

export interface AddStaffStepIndicatorProps {
  readonly isStep2: boolean;
}

const STEPS = [
  { number: 1, label: 'Staff profile' },
  { number: 2, label: 'Login access' },
] as const;

export function AddStaffStepIndicator({ isStep2 }: AddStaffStepIndicatorProps) {
  const currentStep = isStep2 ? 2 : 1;

  return (
    <ol
      aria-label="Add staff steps"
      className="border-border bg-background/60 grid grid-cols-2 gap-2 rounded-md border px-3 py-2"
    >
      {STEPS.map((step) => {
        const isCurrent = step.number === currentStep;
        const isDone = step.number < currentStep;
        return (
          <li key={step.number} className="flex items-center gap-2">
            <span
              className={`text-caption flex h-5 w-5 shrink-0 items-center justify-center rounded-xs border font-semibold tabular-nums ${
                isCurrent
                  ? 'border-primary bg-primary text-white'
                  : isDone
                    ? 'border-success/25 bg-success-soft text-success'
                    : 'border-border bg-surface text-text-muted'
              }`}
            >
              {isDone ? (
                <Check className="h-3 w-3" aria-hidden="true" />
              ) : (
                step.number
              )}
            </span>
            <span
              className={`text-body-sm ${
                isCurrent
                  ? 'text-text font-semibold'
                  : isDone
                    ? 'text-text-secondary font-medium'
                    : 'text-text-muted font-medium'
              }`}
            >
              {step.label}
            </span>
          </li>
        );
      })}
    </ol>
  );
}
