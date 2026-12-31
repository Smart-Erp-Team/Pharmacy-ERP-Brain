import { useRef, useState } from 'react';
import { Loader2, Menu, X } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { LANDING_NAV_LINKS } from '../data/landingContent';
import { LandingMobileNav } from './LandingMobileNav';
import { LandingSignInLink } from './LandingSignInLink';

export interface LandingNavbarProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

const FOCUS_RING =
  'focus-visible:ring-primary/30 rounded-sm focus-visible:ring-2 focus-visible:outline-none';

export function LandingNavbar({
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingNavbarProps) {
  const [isMenuOpen, setIsMenuOpen] = useState(false);
  const menuToggleRef = useRef<HTMLButtonElement>(null);

  return (
    <header className="border-border bg-surface/95 sticky top-0 z-30 border-b">
      <div className="mx-auto flex h-16 max-w-6xl items-center justify-between gap-4 px-4 sm:px-6">
        <a
          href="#top"
          aria-label="ForgeERP home"
          className={`shrink-0 ${FOCUS_RING}`}
        >
          <ForgeErpLogo size={32} subtitle="Pharmacy Operations" />
        </a>

        <nav
          aria-label="Primary"
          className="hidden items-center gap-6 lg:flex xl:gap-7"
        >
          {LANDING_NAV_LINKS.map((link) => (
            <a
              key={link.href}
              href={link.href}
              className={`text-text-secondary hover:text-text text-body-sm font-medium whitespace-nowrap transition-colors duration-150 ${FOCUS_RING}`}
            >
              {link.label}
            </a>
          ))}
        </nav>

        <div className="flex shrink-0 items-center gap-2 sm:gap-2.5">
          <div className="hidden lg:block">
            <Button
              variant="ghost"
              size="sm"
              isLoading={isActivatingTerminal}
              disabled={isActivatingTerminal}
              onClick={onActivateTerminal}
              className="text-text-secondary hover:text-text"
            >
              Activate Terminal
            </Button>
          </div>
          <LandingSignInLink
            to={loginPath}
            disabled={isActivatingTerminal}
            className={buttonVariants({
              variant: 'primary',
              size: 'sm',
              className: isActivatingTerminal
                ? 'pointer-events-none px-3.5 opacity-60'
                : 'px-3.5',
            })}
          >
            Sign in
          </LandingSignInLink>
          <button
            ref={menuToggleRef}
            type="button"
            disabled={isActivatingTerminal}
            aria-label={
              isMenuOpen ? 'Close navigation menu' : 'Open navigation menu'
            }
            title={
              isMenuOpen ? 'Close navigation menu' : 'Open navigation menu'
            }
            aria-expanded={isMenuOpen}
            aria-controls="landing-mobile-nav"
            onClick={() => setIsMenuOpen((prev) => !prev)}
            className="text-text-secondary hover:bg-background hover:text-text focus-visible:ring-primary/30 inline-flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-sm transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60 lg:hidden"
          >
            {isActivatingTerminal ? (
              <Loader2 className="h-5 w-5 animate-spin" aria-hidden="true" />
            ) : isMenuOpen ? (
              <X className="h-5 w-5" aria-hidden="true" />
            ) : (
              <Menu className="h-5 w-5" aria-hidden="true" />
            )}
          </button>
        </div>
      </div>

      <LandingMobileNav
        isOpen={isMenuOpen}
        isActivatingTerminal={isActivatingTerminal}
        toggleRef={menuToggleRef}
        onClose={() => setIsMenuOpen(false)}
        onActivateTerminal={onActivateTerminal}
      />
    </header>
  );
}
