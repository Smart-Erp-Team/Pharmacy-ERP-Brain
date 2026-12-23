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
      className="border-border bg-surface mt-5 grid grid-cols-1 gap-2 rounded-lg border p-3 sm:grid-cols-3"
    >
      {SETUP_STEPS.map((item, idx) => {
        const number = idx + 1;
        const isCurrent = number === currentStep;
        const isDone = number < currentStep;
        return (
          <li key={item.step} className="flex items-center gap-2">
            <span
              className={`text-caption flex h-6 w-6 shrink-0 items-center justify-center rounded-full font-bold ${
                isCurrent
                  ? 'bg-primary text-white'
                  : isDone
                    ? 'bg-success-soft text-success'
                    : 'bg-background text-text-secondary border-border border'
              }`}
            >
              {item.step}
            </span>
            <span
              className={`text-caption leading-tight ${
                isCurrent
                  ? 'text-text font-semibold'
                  : 'text-text-secondary font-medium'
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
