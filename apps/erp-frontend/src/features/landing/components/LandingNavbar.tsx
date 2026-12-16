import { useEffect, useRef, useState } from 'react';
import { Menu, X } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';

export interface LandingNavbarProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

const NAV_LINKS = [
  { href: '#capabilities', label: 'Capabilities' },
  { href: '#offline-pos', label: 'Offline POS' },
  { href: '#ai-readiness', label: 'AI Readiness' },
] as const;

const FOCUS_RING =
  'focus-visible:ring-primary/40 rounded-sm focus-visible:ring-2 focus-visible:outline-none';

export function LandingNavbar({
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingNavbarProps) {
  const [isMenuOpen, setIsMenuOpen] = useState(false);
  const menuToggleRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!isMenuOpen) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      setIsMenuOpen(false);
      menuToggleRef.current?.focus();
    };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [isMenuOpen]);

  const handleMobileActivate = () => {
    setIsMenuOpen(false);
    onActivateTerminal();
  };

  const signInClass = buttonVariants({
    variant: 'primary',
    size: 'sm',
    className: isActivatingTerminal ? 'pointer-events-none opacity-60' : '',
  });
  const menuToggleClass = buttonVariants({
    variant: 'ghost',
    size: 'icon',
    className: 'md:hidden',
  });

  return (
    <header className="border-border bg-surface/90 sticky top-0 z-30 border-b backdrop-blur-sm">
      <div className="mx-auto flex h-16 max-w-6xl items-center justify-between gap-3 px-4 sm:px-6">
        <a
          href="#top"
          aria-label="ForgeERP home"
          className={`shrink-0 ${FOCUS_RING}`}
        >
          <ForgeErpLogo size={32} subtitle="Pharmacy Operations" />
        </a>

        <nav aria-label="Primary" className="hidden items-center gap-6 md:flex">
          {NAV_LINKS.map((link) => (
            <a
              key={link.href}
              href={link.href}
              className={`text-body text-text-secondary hover:text-text font-medium transition-colors ${FOCUS_RING}`}
            >
              {link.label}
            </a>
          ))}
        </nav>

        <div className="flex shrink-0 items-center gap-2 sm:gap-2.5">
          <div className="hidden md:block">
            <Button
              variant="secondary"
              size="sm"
              isLoading={isActivatingTerminal}
              disabled={isActivatingTerminal}
              onClick={onActivateTerminal}
            >
              Activate Terminal
            </Button>
          </div>
          <Link
            to={loginPath}
            aria-disabled={isActivatingTerminal || undefined}
            onClick={(e) => {
              if (isActivatingTerminal) e.preventDefault();
            }}
            className={signInClass}
          >
            Sign in
          </Link>
          <button
            ref={menuToggleRef}
            type="button"
            disabled={isActivatingTerminal}
            aria-label={
              isMenuOpen ? 'Close navigation menu' : 'Open navigation menu'
            }
            aria-expanded={isMenuOpen}
            aria-controls="landing-mobile-nav"
            onClick={() => setIsMenuOpen((prev) => !prev)}
            className={menuToggleClass}
          >
            {isMenuOpen ? (
              <X className="h-4 w-4" aria-hidden="true" />
            ) : (
              <Menu className="h-4 w-4" aria-hidden="true" />
            )}
          </button>
        </div>
      </div>

      {isMenuOpen && (
        <nav
          id="landing-mobile-nav"
          aria-label="Mobile navigation"
          className="border-border bg-surface border-t px-4 py-3 md:hidden"
        >
          <div className="flex flex-col gap-2">
            {NAV_LINKS.map((link) => (
              <a
                key={link.href}
                href={link.href}
                onClick={() => setIsMenuOpen(false)}
                className={`text-body text-text-secondary hover:bg-background hover:text-text px-2.5 py-2 font-medium transition-colors ${FOCUS_RING}`}
              >
                {link.label}
              </a>
            ))}
            <div className="border-border mt-1 border-t pt-2.5">
              <Button
                variant="secondary"
                size="sm"
                fullWidth
                isLoading={isActivatingTerminal}
                disabled={isActivatingTerminal}
                onClick={handleMobileActivate}
              >
                Activate Terminal
              </Button>
            </div>
          </div>
        </nav>
      )}
    </header>
  );
}
