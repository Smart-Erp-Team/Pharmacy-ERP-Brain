import { CloudCog, KeyRound, RefreshCw } from 'lucide-react';
import { Card } from '../../../components/ui/Card';

interface ArchitectureStep {
  readonly stepNumber: string;
  readonly title: string;
  readonly description: string;
  readonly icon: typeof CloudCog;
}

const WORKFLOW_STEPS: readonly ArchitectureStep[] = [
  {
    stepNumber: '1',
    title: '1. Manage in Cloud Hub',
    description:
      'Configure branches, staff, products, units, and reorder thresholds centrally.',
    icon: CloudCog,
  },
  {
    stepNumber: '2',
    title: '2. Activate Branch Terminals',
    description:
      'Issue a 15-minute single-use token to bind each branch POS and hydrate its full stock & sales history.',
    icon: KeyRound,
  },
  {
    stepNumber: '3',
    title: '3. Sell Offline & Auto-Sync',
    description:
      'Process sales and returns locally at full speed; queued outbox operations sync automatically to Cloud.',
    icon: RefreshCw,
  },
] as const;

export function LandingArchitectureSection() {
  return (
    <section
      id="offline-pos"
      aria-labelledby="offline-pos-heading"
      className="border-border bg-background scroll-mt-20 border-t py-14 sm:py-16"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-caption text-primary font-semibold tracking-wider uppercase">
            How Dual-Runtime Works
          </p>
          <h2
            id="offline-pos-heading"
            className="text-display text-text mt-1.5 tracking-tight"
          >
            Central control in Cloud, uninterrupted checkout at the counter
          </h2>
          <p className="text-body text-text-secondary mt-2 leading-relaxed">
            Each branch runs its own BranchLocal POS runtime for continuous
            cashier operations and synchronizes safely with Cloud Hub.
          </p>
        </div>

        <Card className="mt-8 p-6 sm:p-8">
          <ol className="grid grid-cols-1 gap-6 md:grid-cols-3 md:gap-8">
            {WORKFLOW_STEPS.map((step) => {
              const Icon = step.icon;
              return (
                <li
                  key={step.stepNumber}
                  className="border-border flex flex-col gap-3 border-b pb-6 last:border-b-0 last:pb-0 md:border-r md:border-b-0 md:pr-8 md:pb-0 md:last:border-r-0 md:last:pr-0"
                >
                  <div className="flex items-center gap-3">
                    <span className="bg-primary-soft text-primary flex h-9 w-9 shrink-0 items-center justify-center rounded-md">
                      <Icon className="h-4 w-4" aria-hidden="true" />
                    </span>
                    <span className="text-caption text-text-muted font-semibold tracking-wide uppercase">
                      {`Step ${step.stepNumber}`}
                    </span>
                  </div>
                  <h3 className="text-title text-text">{step.title}</h3>
                  <p className="text-body text-text-secondary leading-relaxed">
                    {step.description}
                  </p>
                </li>
              );
            })}
          </ol>
        </Card>
      </div>
    </section>
  );
}
