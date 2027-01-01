import { ShieldAlert } from 'lucide-react';
import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../components/ui/buttonStyles';

export interface ForbiddenPageProps {
  homePath?: string;
  reason?: string;
}

/**
 * 403 screen shown when the session may not open a screen
 * (role gate and runtime gate).
 */
export function ForbiddenPage({ homePath, reason }: ForbiddenPageProps) {
  return (
    <div
      data-testid="role-gate-forbidden"
      className="flex min-h-[55vh] flex-col items-center justify-center p-6 text-center"
    >
      <section className="border-border bg-surface flex w-full max-w-md flex-col items-center rounded-lg border p-8 shadow-xs">
        <span className="bg-danger-soft text-danger mb-4 flex h-11 w-11 items-center justify-center rounded-md">
          <ShieldAlert
            className="h-5 w-5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
        <h1 className="text-display text-text">403 Forbidden</h1>
        <p className="text-body-sm text-text-secondary mt-2 leading-relaxed">
          You do not have the required permissions to view this section.
        </p>
        {reason ? (
          <p className="text-caption text-text-muted mt-2 leading-relaxed">
            {reason}
          </p>
        ) : null}
        {homePath ? (
          <Link
            to={homePath}
            className={buttonVariants({
              variant: 'primary',
              className: 'mt-6',
            })}
          >
            Back to overview
          </Link>
        ) : null}
      </section>
    </div>
  );
}
