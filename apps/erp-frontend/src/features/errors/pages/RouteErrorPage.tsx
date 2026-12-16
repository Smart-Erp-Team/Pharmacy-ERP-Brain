import { Link, useRouteError } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Card } from '../../../components/ui/Card';

export function RouteErrorPage({ homePath }: { homePath: string }) {
  const error = useRouteError();
  return (
    <main className="bg-background text-text flex min-h-screen items-center justify-center p-6">
      <Card className="flex w-full max-w-lg flex-col gap-4 p-6">
        <h1 className="text-title font-semibold">
          This page could not be displayed
        </h1>
        <Alert variant="danger">
          Reload the page or return to the overview. Check pending transactions
          before trying again.
          {import.meta.env.DEV && error instanceof Error && (
            <p className="mt-2 font-mono break-words">{error.message}</p>
          )}
        </Alert>
        <div className="flex flex-wrap gap-2">
          <Button onClick={() => window.location.reload()}>Reload page</Button>
          <Link
            to={homePath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            Back to overview
          </Link>
        </div>
      </Card>
    </main>
  );
}
