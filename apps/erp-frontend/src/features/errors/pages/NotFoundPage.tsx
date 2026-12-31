import { FileQuestion } from 'lucide-react';
import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../components/ui/buttonStyles';

export interface NotFoundPageProps {
  homePath?: string;
}

/** 404 screen for an unknown route. Never guesses a destination for the user. */
export function NotFoundPage({ homePath }: NotFoundPageProps) {
  return (
    <div
      data-testid="not-found"
      className="flex min-h-[55vh] flex-col items-center justify-center p-6 text-center"
    >
      <section className="border-border bg-surface flex w-full max-w-md flex-col items-center rounded-lg border p-8 shadow-xs">
        <span className="bg-info-soft text-info mb-4 flex h-11 w-11 items-center justify-center rounded-md">
          <FileQuestion
            className="h-5 w-5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
        <h1 className="text-display text-text">404 Not Found</h1>
        <p className="text-body-sm text-text-secondary mt-2 leading-relaxed">
          This screen does not exist in the workspace.
        </p>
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
