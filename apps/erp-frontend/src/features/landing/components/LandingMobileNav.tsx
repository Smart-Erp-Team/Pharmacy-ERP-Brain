import { useEffect, useRef, type RefObject } from 'react';
import { Button } from '../../../components/ui/Button';
import { LANDING_NAV_LINKS } from '../data/landingContent';

export interface LandingMobileNavProps {
  readonly isOpen: boolean;
  readonly isActivatingTerminal: boolean;
  readonly toggleRef: RefObject<HTMLButtonElement | null>;
  readonly onClose: () => void;
  readonly onActivateTerminal: () => void;
}

const FOCUS_RING =
  'focus-visible:ring-primary/30 rounded-sm focus-visible:ring-2 focus-visible:outline-none';

export function LandingMobileNav({
  isOpen,
  isActivatingTerminal,
  toggleRef,
  onClose,
  onActivateTerminal,
}: LandingMobileNavProps) {
  const navRef = useRef<HTMLElement>(null);

  useEffect(() => {
    if (!isOpen) return;

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      event.preventDefault();
      onClose();
      toggleRef.current?.focus();
    };

    const handlePointerDown = (event: MouseEvent) => {
      const target = event.target;
      if (!(target instanceof Node)) return;
      if (
        navRef.current?.contains(target) ||
        toggleRef.current?.contains(target)
      ) {
        return;
      }
      onClose();
    };

    const mediaQuery =
      typeof window !== 'undefined' && typeof window.matchMedia === 'function'
        ? window.matchMedia('(min-width: 1024px)')
        : null;
    const handleResize = (event: MediaQueryListEvent) => {
      if (event.matches) onClose();
    };

    document.addEventListener('keydown', handleKeyDown);
    document.addEventListener('mousedown', handlePointerDown);
    mediaQuery?.addEventListener('change', handleResize);
    return () => {
      document.removeEventListener('keydown', handleKeyDown);
      document.removeEventListener('mousedown', handlePointerDown);
      mediaQuery?.removeEventListener('change', handleResize);
    };
  }, [isOpen, onClose, toggleRef]);

  if (!isOpen) return null;

  return (
    <nav
      ref={navRef}
      id="landing-mobile-nav"
      aria-label="Mobile navigation"
      className="border-border bg-surface border-t px-4 py-3.5 shadow-sm lg:hidden"
    >
      <div className="flex flex-col gap-1">
        {LANDING_NAV_LINKS.map((link) => (
          <a
            key={link.href}
            href={link.href}
            onClick={onClose}
            className={`text-text-secondary hover:bg-background hover:text-text text-body px-3 py-2.5 font-medium transition-colors duration-150 ${FOCUS_RING}`}
          >
            {link.label}
          </a>
        ))}
        <div className="border-border mt-2 border-t pt-3">
          <Button
            variant="secondary"
            size="md"
            fullWidth
            isLoading={isActivatingTerminal}
            disabled={isActivatingTerminal}
            onClick={() => {
              onClose();
              onActivateTerminal();
            }}
            className="h-10"
          >
            Activate Terminal
          </Button>
        </div>
      </div>
    </nav>
  );
}
