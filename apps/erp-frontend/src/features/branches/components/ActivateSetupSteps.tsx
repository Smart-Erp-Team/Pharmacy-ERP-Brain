import { Check } from 'lucide-react';

const SETUP_STEPS = [
  { step: '1', label: 'Get activation code in Central Office' },
  { step: '2', label: 'Activate terminal' },
  { step: '3', label: 'Sign in offline' },
] as const;

export interface ActivateSetupStepsProps {
  readonly currentStep?: 1 | 2 | 3;
}

/**
 * Compact 3-step onboarding strip for BranchLocal activation and device enrollment.
 */
export function ActivateSetupSteps({
  currentStep = 2,
}: ActivateSetupStepsProps) {
  return (
    <ol
      aria-label="Terminal setup steps"
      className="border-border bg-surface mt-5 grid grid-cols-1 gap-2.5 rounded-lg border px-3.5 py-3 shadow-xs sm:grid-cols-3"
    >
      {SETUP_STEPS.map((item, idx) => {
        const number = idx + 1;
        const isCurrent = number === currentStep;
        const isDone = number < currentStep;
        return (
          <li key={item.step} className="flex items-center gap-2.5">
            <span
              className={`text-caption flex h-6 w-6 shrink-0 items-center justify-center rounded-sm border font-semibold tabular-nums transition-colors duration-150 ${
                isCurrent
                  ? 'border-primary bg-primary text-white shadow-xs'
                  : isDone
                    ? 'border-success/25 bg-success-soft text-success'
                    : 'border-border bg-background text-text-muted'
              }`}
            >
              {isDone ? (
                <Check className="h-3.5 w-3.5" aria-hidden="true" />
              ) : (
                item.step
              )}
            </span>
            <span
              className={`text-caption leading-snug ${
                isCurrent
                  ? 'text-text font-semibold'
                  : isDone
                    ? 'text-text-secondary font-medium'
                    : 'text-text-muted font-medium'
              }`}
            >
              {item.label}
            </span>
          </li>
        );
      })}
    </ol>
  );
}
