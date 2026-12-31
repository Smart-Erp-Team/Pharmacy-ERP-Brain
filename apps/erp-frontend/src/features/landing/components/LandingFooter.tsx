import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { LANDING_NAV_LINKS } from '../data/landingContent';
import { LandingSignInLink } from './LandingSignInLink';

export interface LandingFooterProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

const FOCUS_RING =
  'focus-visible:ring-primary/30 rounded-sm focus-visible:ring-2 focus-visible:outline-none';

export function LandingFooter({
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingFooterProps) {
  return (
    <footer className="border-border bg-surface border-t">
      <div className="mx-auto grid max-w-6xl grid-cols-1 gap-8 px-4 py-12 sm:px-6 md:grid-cols-12">
        <div className="flex flex-col gap-3 md:col-span-5">
          <ForgeErpLogo size={32} subtitle="Pharmacy Operations" />
          <p className="text-text-secondary max-w-sm text-sm leading-relaxed">
            Built for modern multi-branch pharmacies—unifying Central Office
            governance, live AI Insights, and resilient offline checkout at
            every branch counter.
          </p>
        </div>

        <nav
          aria-label="Footer sections"
          className="flex flex-col gap-2.5 md:col-span-4"
        >
          <p className="text-text text-xs font-semibold tracking-wider uppercase">
            Explore
          </p>
          <div className="flex flex-wrap gap-x-5 gap-y-2 md:flex-col md:gap-y-2">
            {LANDING_NAV_LINKS.map((link) => (
              <a
                key={link.href}
                href={link.href}
                className={`text-text-secondary hover:text-text w-fit text-sm font-medium transition-colors duration-150 ${FOCUS_RING}`}
              >
                {link.label}
              </a>
            ))}
          </div>
        </nav>

        <nav
          aria-label="Footer actions"
          className="flex flex-col gap-2.5 md:col-span-3"
        >
          <p className="text-text text-xs font-semibold tracking-wider uppercase">
            Workspace
          </p>
          <LandingSignInLink
            to={loginPath}
            disabled={isActivatingTerminal}
            className={`text-text-secondary hover:text-text w-fit text-sm font-medium transition-colors duration-150 ${FOCUS_RING} ${isActivatingTerminal ? 'pointer-events-none opacity-60' : ''}`}
          >
            Sign in
          </LandingSignInLink>
          <button
            type="button"
            disabled={isActivatingTerminal}
            onClick={onActivateTerminal}
            className={`text-text-secondary hover:text-text w-fit cursor-pointer text-sm font-medium transition-colors duration-150 disabled:cursor-not-allowed disabled:opacity-60 ${FOCUS_RING}`}
          >
            Activate Branch Terminal
          </button>
        </nav>
      </div>

      <div className="border-border border-t">
        <div className="mx-auto flex max-w-6xl flex-col items-start justify-between gap-2 px-4 py-4 sm:flex-row sm:items-center sm:px-6">
          <p className="text-text-secondary text-xs sm:text-sm">
            ForgeERP · Pharmacy Management Platform
          </p>
          <p className="text-text-muted text-xs">
            Central Office · Offline Branch POS · Live AI Insights
          </p>
        </div>
      </div>
    </footer>
  );
}
