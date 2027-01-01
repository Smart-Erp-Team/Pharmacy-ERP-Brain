import { ArrowRight, Loader } from 'lucide-react';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { LandingSignInLink } from './LandingSignInLink';

export interface LandingClosingCtaBandProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

export function LandingClosingCtaBand({
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingClosingCtaBandProps) {
  return (
    <section
      aria-labelledby="closing-cta-heading"
      className="bg-sidebar text-white"
    >
      <div className="mx-auto flex max-w-6xl flex-col gap-6 px-4 py-14 sm:px-6 lg:flex-row lg:items-center lg:justify-between lg:py-16">
        <div className="max-w-2xl">
          <p className="text-sidebar-muted text-xs font-semibold tracking-wider uppercase">
            Ready for Your Pharmacy Team
          </p>
          <h2
            id="closing-cta-heading"
            className="mt-2 text-2xl font-bold tracking-[-0.025em] text-white sm:text-[28px]"
          >
            Keep every counter moving and every branch in sync.
          </h2>
          <p className="text-sidebar-muted mt-2 text-sm leading-relaxed sm:text-[15px]">
            Sign in to Central Office for catalog governance and live AI
            Insights, or enroll a local branch counter PC in minutes.
          </p>
        </div>

        <div className="flex w-full shrink-0 flex-col gap-3 sm:w-auto sm:flex-row sm:items-center">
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
            <span>Sign in to Central Office</span>
            <ArrowRight className="h-4 w-4 shrink-0" aria-hidden="true" />
          </LandingSignInLink>

          <button
            type="button"
            disabled={isActivatingTerminal}
            aria-busy={isActivatingTerminal || undefined}
            onClick={onActivateTerminal}
            className="text-body-sm relative inline-flex h-10 cursor-pointer items-center justify-center rounded-sm border border-white/20 bg-white/5 px-5 font-medium whitespace-nowrap text-white transition-colors duration-150 select-none hover:border-white/35 hover:bg-white/10 focus-visible:ring-2 focus-visible:ring-white/40 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-55"
          >
            {isActivatingTerminal ? (
              <>
                <span className="invisible">Activate Branch Terminal</span>
                <span className="pointer-events-none absolute inset-0 flex items-center justify-center">
                  <Loader className="h-4 w-4 animate-spin" aria-hidden="true" />
                </span>
              </>
            ) : (
              'Activate Branch Terminal'
            )}
          </button>
        </div>
      </div>
    </section>
  );
}
