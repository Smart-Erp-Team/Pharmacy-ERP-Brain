import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../../lib/api/errorFormatting';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { Link } from 'react-router-dom';
import { Alert, type AlertVariant } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Card } from '../../../../components/ui/Card';
import { ApiClientError } from '../../../../lib/api/client';

export interface SalesInvoiceErrorStateProps {
  error: unknown;
  invoicesPath: string;
  onRetry: () => void;
}

interface ErrorPresentation {
  testId: string;
  variant: AlertVariant;
  title: string;
  message: string;
  showRetry: boolean;
}

function describeInvoiceError(error: unknown): ErrorPresentation {
  if (error instanceof ApiClientError) {
    if (error.status === 403 || error.code === 'FORBIDDEN_BRANCH') {
      return {
        testId: 'invoice-forbidden-error',
        variant: 'danger',
        title:
          'Access restricted — you do not have permission for this branch.',
        message: formatApiErrorMessage(
          error,
          'You do not have access to view invoices for this branch.'
        ),
        showRetry: false,
      };
    }

    if (error.status === 404 || error.code === 'NOT_FOUND') {
      return {
        testId: 'invoice-not-found-error',
        variant: 'warning',
        title: 'Invoice not found',
        message: formatApiErrorMessage(
          error,
          'The requested sales invoice could not be found or is unavailable in this environment.'
        ),
        showRetry: false,
      };
    }

    return {
      testId: 'invoice-load-error',
      variant: 'danger',
      title: 'Could not load sales invoice',
      message: formatApiErrorMessage(
        error,
        'Unable to load the sales invoice.'
      ),
      showRetry: true,
    };
  }

  return {
    testId: 'invoice-load-error',
    variant: 'danger',
    title: 'Could not load sales invoice',
    message:
      error instanceof Error && error.message.trim().length > 0
        ? error.message
        : 'An unexpected error occurred while loading this sales invoice.',
    showRetry: true,
  };
}

export function SalesInvoiceErrorState({
  error,
  invoicesPath,
  onRetry,
}: SalesInvoiceErrorStateProps) {
  const presentation = describeInvoiceError(error);

  return (
    <Card className="p-6">
      <div data-testid={presentation.testId} className="flex flex-col gap-4">
        <Alert
          variant={presentation.variant}
          title={presentation.title}
          supportRef={getServerSupportTraceId(error)}
        >
          {presentation.message}
        </Alert>
        <div className="flex flex-wrap items-center justify-end gap-2">
          <Link
            to={invoicesPath}
            className={buttonVariants({ variant: 'secondary' })}
          >
            Back to invoices
          </Link>
          {presentation.showRetry ? (
            <Button variant="primary" onClick={onRetry}>
              Retry
            </Button>
          ) : null}
        </div>
      </div>
    </Card>
  );
}
