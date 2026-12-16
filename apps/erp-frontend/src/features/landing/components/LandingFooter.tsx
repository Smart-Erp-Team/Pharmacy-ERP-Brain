import { Link } from 'react-router-dom';

export interface LandingFooterProps {
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

export function LandingFooter({
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingFooterProps) {
  return (
    <footer className="border-border bg-surface border-t">
      <div className="mx-auto flex max-w-6xl flex-col items-start justify-between gap-3 px-4 py-6 sm:flex-row sm:items-center sm:px-6">
        <p className="text-body-sm text-text-secondary">
          ForgeERP · Multi-Tenant Pharmacy Operations Platform
        </p>
        <nav aria-label="Footer" className="flex flex-wrap items-center gap-4">
          <Link
            to={loginPath}
            aria-disabled={isActivatingTerminal || undefined}
            onClick={(event) => {
              if (isActivatingTerminal) event.preventDefault();
            }}
            className={`text-body-sm text-text-secondary hover:text-primary focus-visible:ring-primary/40 rounded-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none ${isActivatingTerminal ? 'pointer-events-none opacity-60' : ''}`}
          >
            Sign in
          </Link>
          <button
            type="button"
            disabled={isActivatingTerminal}
            onClick={onActivateTerminal}
            className="text-body-sm text-text-secondary hover:text-primary focus-visible:ring-primary/40 cursor-pointer rounded-sm font-medium transition-colors focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60"
          >
            Activate Branch Terminal
          </button>
        </nav>
      </div>
    </footer>
  );
}
