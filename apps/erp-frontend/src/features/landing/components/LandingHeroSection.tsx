import { ArrowRight } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { HERO_TRUST_PILLARS } from '../data/landingContent';
import { LandingArchitecturePreviewCard } from './LandingArchitecturePreviewCard';
import { LandingSignInLink } from './LandingSignInLink';

export interface LandingHeroSectionProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onOpenOnboarding: () => void;
  readonly onActivateTerminal: () => void;
}

export function LandingHeroSection({
  loginPath,
  isActivatingTerminal,
  onOpenOnboarding,
  onActivateTerminal,
}: LandingHeroSectionProps) {
  return (
    <section
      id="top"
      className="bg-surface border-border overflow-x-clip border-b pt-14 pb-12 sm:pt-18 sm:pb-14 lg:pt-20 lg:pb-16"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="grid grid-cols-1 items-center gap-10 lg:grid-cols-12 lg:gap-12">
          <div className="flex flex-col items-start gap-5 lg:col-span-5">
            <Badge
              variant="info"
              dot
              className="max-w-full py-1 text-left whitespace-normal"
            >
              Multi-Branch Pharmacy ERP · Central Office + Offline POS
            </Badge>

            <h1 className="text-text text-3xl leading-[1.1] font-bold tracking-[-0.03em] sm:text-4xl lg:text-[42px] lg:leading-[1.08]">
              Run every pharmacy branch smoothly — online or offline.
            </h1>

            <p className="text-text-secondary max-w-lg text-sm leading-relaxed sm:text-[15px]">
              Unify Central Office catalog and branch governance, offline-safe
              branch POS checkout, and live AI demand forecasting — built so
              owners, pharmacists, and cashiers can start in minutes.
            </p>

            <div className="flex w-full flex-col gap-3 pt-1 sm:w-auto sm:flex-row sm:flex-wrap sm:items-center">
              <LandingSignInLink
                to={loginPath}
                disabled={isActivatingTerminal}
                className={buttonVariants({
                  variant: 'primary',
                  size: 'md',
                  className: isActivatingTerminal
                    ? 'pointer-events-none h-10 px-5 opacity-60'
                    : 'h-10 px-5',
                })}
              >
                Sign in
              </LandingSignInLink>
              <Button
                variant="secondary"
                size="md"
                disabled={isActivatingTerminal}
                className="h-10 px-5"
                onClick={onOpenOnboarding}
              >
                See how it works
              </Button>
            </div>

            <p className="text-text-secondary flex flex-wrap items-center gap-x-1.5 gap-y-1 pt-0.5 text-sm">
              <span>Setting up a branch POS device?</span>
              <button
                type="button"
                disabled={isActivatingTerminal}
                onClick={onActivateTerminal}
                className="text-primary hover:text-primary-hover focus-visible:ring-primary/30 inline-flex cursor-pointer items-center gap-1 rounded-sm font-semibold transition-colors duration-150 hover:underline focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60"
              >
                <span>Activate Branch Terminal</span>
                <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
              </button>
            </p>
          </div>

          <LandingArchitecturePreviewCard />
        </div>

        <ul
          aria-label="Core platform pillars"
          className="border-border divide-border mt-12 grid grid-cols-1 divide-y border-t pt-8 sm:grid-cols-2 sm:gap-x-8 sm:gap-y-6 sm:divide-y-0 lg:mt-14 lg:grid-cols-4 lg:gap-0 lg:divide-x"
        >
          {HERO_TRUST_PILLARS.map((pillar) => {
            const Icon = pillar.icon;
            return (
              <li
                key={pillar.title}
                className="flex items-start gap-3 py-4 first:pt-0 last:pb-0 sm:py-0 lg:px-6 lg:first:pl-0 lg:last:pr-0"
              >
                <span
                  className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md ${pillar.iconTone}`}
                >
                  <Icon
                    className="h-4 w-4"
                    strokeWidth={1.75}
                    aria-hidden="true"
                  />
                </span>
                <div className="min-w-0">
                  <p className="text-text text-body-sm font-semibold">
                    {pillar.title}
                  </p>
                  <p className="text-text-secondary mt-0.5 text-xs leading-relaxed">
                    {pillar.description}
                  </p>
                </div>
              </li>
            );
          })}
        </ul>
      </div>
    </section>
  );
}
