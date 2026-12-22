import { FileQuestion } from 'lucide-react';
import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../components/ui/buttonStyles';
export interface NotFoundPageProps {
  homePath?: string;
}

/**
 * 404 screen for an unknown route. It never guesses a destination for the user.
 */
export function NotFoundPage({ homePath }: NotFoundPageProps) {
  return (
    <div
      data-testid="not-found"
      className="flex min-h-[50vh] flex-col items-center justify-center p-6 text-center"
    >
      <div className="border-border bg-surface flex max-w-md flex-col items-center rounded-xl border p-8 shadow-sm">
        <span className="bg-info-soft text-info ring-info/20 mb-4 flex h-12 w-12 items-center justify-center rounded-xl ring-1 ring-inset">
          <FileQuestion
            className="h-6 w-6"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
        <h1 className="text-display text-text">404 Not Found</h1>
        <p className="text-body text-text-secondary mt-2">
          This screen does not exist in the workspace.
        </p>
        {homePath ? (
          <Link
            to={homePath}
            className={buttonVariants({
              variant: 'primary',
              className: 'mt-5',
            })}
          >
            Back to overview
          </Link>
        ) : null}
      </div>
    </div>
  );
}
