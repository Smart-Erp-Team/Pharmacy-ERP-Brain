import { isRouteErrorResponse, Link, useRouteError } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Card } from '../../../components/ui/Card';
import { ApiClientError } from '../../../lib/api/client';
import {
  formatFriendlyApiErrorMessage,
  getApiErrorTitle,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';

export function RouteErrorPage({ homePath }: { homePath: string }) {
  const error = useRouteError();
  const supportRef = getServerSupportTraceId(error);

  let heading = 'This page could not be displayed';
  let body =
    'Reload the page or return to the overview. Check pending transactions before trying again.';

  if (isRouteErrorResponse(error)) {
    if (error.status === 404) {
      heading = 'Page not found';
      body = 'This screen does not exist in the workspace.';
    } else if (error.status === 403) {
      heading = 'Access denied';
      body = 'You do not have permission to view this page.';
    }
  } else if (error instanceof ApiClientError) {
    heading = getApiErrorTitle(error, heading);
    body = formatFriendlyApiErrorMessage(error, body);
  }

  return (
    <main className="bg-background text-text flex min-h-screen items-center justify-center p-6">
      <Card className="flex w-full max-w-lg flex-col gap-4 p-6">
        <h1 className="text-title font-semibold">{heading}</h1>
        <Alert variant="danger" supportRef={supportRef}>
          {body}
          {import.meta.env.DEV &&
            error instanceof Error &&
            !(error instanceof ApiClientError) && (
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
