import { ArrowRight } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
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
      className="bg-background relative overflow-x-clip py-12 sm:py-16 lg:py-20"
    >
      <div
        aria-hidden="true"
        className="pointer-events-none absolute inset-0"
        style={{
          background:
            'radial-gradient(640px circle at 12% 10%, color-mix(in srgb, var(--color-primary) 9%, transparent), transparent 62%), radial-gradient(540px circle at 88% 18%, color-mix(in srgb, var(--color-ai) 9%, transparent), transparent 62%)',
        }}
      />

      <div className="relative mx-auto grid max-w-6xl grid-cols-1 items-center gap-10 px-4 sm:px-6 lg:grid-cols-12 lg:gap-12">
        <div className="flex flex-col items-start gap-5 lg:col-span-6">
          <Badge
            variant="info"
            dot
            className="max-w-full py-1 text-left whitespace-normal"
          >
            Multi-Branch Pharmacy ERP · Cloud + Offline POS
          </Badge>

          <h1 className="text-text text-3xl leading-[1.16] font-bold tracking-tight sm:text-4xl lg:text-[42px] lg:leading-[1.14]">
            Run every pharmacy branch smoothly — online or offline.
          </h1>

          <p className="text-text-secondary max-w-2xl text-sm leading-relaxed sm:text-[15px]">
            Centralized medicine catalog, FEFO batch &amp; expiry tracking, fast
            cashier POS, safe returns, and automatic branch-to-cloud sync built
            so pharmacy owners, pharmacists, and cashiers can start in minutes.
          </p>

          <div className="flex w-full flex-col gap-3 sm:w-auto sm:flex-row sm:flex-wrap sm:items-center">
            <LandingSignInLink
              to={loginPath}
              disabled={isActivatingTerminal}
              className={buttonVariants({
                variant: 'primary',
                size: 'md',
                className: isActivatingTerminal
                  ? 'pointer-events-none h-10 px-4 opacity-60'
                  : 'h-10 px-4',
              })}
            >
              Sign in to Cloud Hub
            </LandingSignInLink>
            <Button
              variant="secondary"
              size="md"
              disabled={isActivatingTerminal}
              className="h-10 px-4"
              onClick={onOpenOnboarding}
            >
              Get Started / New Organization
            </Button>
          </div>

          <p className="text-text-secondary flex flex-wrap items-center gap-x-1.5 gap-y-1 text-sm">
            <span>Setting up a branch POS device?</span>
            <button
              type="button"
              disabled={isActivatingTerminal}
              onClick={onActivateTerminal}
              className="text-primary hover:text-primary-hover focus-visible:ring-primary/40 inline-flex cursor-pointer items-center gap-1 rounded-sm font-semibold transition-colors hover:underline focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60"
            >
              <span>Activate Branch Terminal</span>
              <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
            </button>
          </p>
        </div>

        <LandingArchitecturePreviewCard />
      </div>
    </section>
  );
}
