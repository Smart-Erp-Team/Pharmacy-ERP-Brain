import { AlertTriangle } from 'lucide-react';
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
        <div className="flex items-center gap-3">
          <span className="bg-danger-soft text-danger flex h-10 w-10 shrink-0 items-center justify-center rounded-md">
            <AlertTriangle
              className="h-5 w-5"
              strokeWidth={1.75}
              aria-hidden="true"
            />
          </span>
          <h1 className="text-title text-text font-semibold">{heading}</h1>
        </div>
        <Alert variant="danger" supportRef={supportRef}>
          {body}
          {import.meta.env.DEV &&
            error instanceof Error &&
            !(error instanceof ApiClientError) && (
              <p className="mt-2 font-mono break-words">{error.message}</p>
            )}
        </Alert>
        <div className="flex flex-wrap justify-end gap-2 pt-1">
          <Link
            to={homePath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            Back to overview
          </Link>
          <Button onClick={() => window.location.reload()}>Reload page</Button>
        </div>
      </Card>
    </main>
  );
}
