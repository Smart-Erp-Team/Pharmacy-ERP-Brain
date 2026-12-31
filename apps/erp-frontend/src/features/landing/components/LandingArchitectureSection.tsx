import { Card } from '../../../components/ui/Card';
import { DUAL_RUNTIME_STEPS } from '../data/landingContent';
import { LandingRuntimeComparisonGrid } from './LandingRuntimeComparisonGrid';

export function LandingArchitectureSection() {
  return (
    <section
      id="offline-pos"
      aria-labelledby="offline-pos-heading"
      className="border-border bg-surface scroll-mt-20 border-t py-16 sm:py-20"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-primary text-xs font-semibold tracking-wider uppercase">
            Central Office &amp; Branch Terminal Offline POS
          </p>
          <h2
            id="offline-pos-heading"
            className="text-text mt-1.5 text-2xl font-bold tracking-tight sm:text-[28px]"
          >
            Central control in Central Office, uninterrupted checkout at the
            counter
          </h2>
          <p className="text-text-secondary mt-2 text-sm leading-relaxed sm:text-[15px]">
            Every pharmacy branch gets its own local checkout workspace so sales
            never wait on your Internet connection, while Central Office keeps
            every branch in sync.
          </p>
        </div>

        <Card className="mt-8 p-6 sm:p-8">
          <ol className="grid grid-cols-1 gap-6 md:grid-cols-3 md:gap-8">
            {DUAL_RUNTIME_STEPS.map((step) => {
              const Icon = step.icon;
              return (
                <li
                  key={step.stepNumber}
                  className="border-border flex flex-col gap-3 border-b pb-6 last:border-b-0 last:pb-0 md:border-r md:border-b-0 md:pr-8 md:pb-0 md:last:border-r-0 md:last:pr-0"
                >
                  <div className="flex items-center gap-3">
                    <span className="bg-primary-soft text-primary flex h-9 w-9 shrink-0 items-center justify-center rounded-md">
                      <Icon
                        className="h-4 w-4"
                        strokeWidth={1.75}
                        aria-hidden="true"
                      />
                    </span>
                    <span className="text-primary text-xs font-semibold tracking-wide uppercase tabular-nums">
                      {`Step ${step.stepNumber}`}
                    </span>
                  </div>
                  <h3 className="text-text text-base font-semibold">
                    {step.heading}
                  </h3>
                  <p className="text-text-secondary text-sm leading-relaxed">
                    {step.description}
                  </p>
                </li>
              );
            })}
          </ol>
        </Card>

        <LandingRuntimeComparisonGrid />
      </div>
    </section>
  );
}
