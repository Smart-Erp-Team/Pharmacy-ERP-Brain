import {
  formatFriendlyApiErrorMessage,
  formatTransportErrorMessage,
  getServerSupportTraceId,
  isRetryableApiError,
} from '../../../../lib/api/errorFormatting';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { ArrowLeft } from 'lucide-react';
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
    if (error.code === 'FORBIDDEN_BRANCH') {
      return {
        testId: 'invoice-forbidden-error',
        variant: 'danger',
        title:
          'Access restricted — you do not have permission for this branch.',
        message: formatFriendlyApiErrorMessage(
          error,
          'You do not have access to view invoices for this branch.'
        ),
        showRetry: false,
      };
    }

    if (error.code === 'FORBIDDEN' || error.status === 403) {
      return {
        testId: 'invoice-forbidden-error',
        variant: 'danger',
        title: 'Access denied',
        message: formatFriendlyApiErrorMessage(
          error,
          'You do not have permission to view this invoice.'
        ),
        showRetry: false,
      };
    }

    if (error.status === 404 || error.code === 'NOT_FOUND') {
      return {
        testId: 'invoice-not-found-error',
        variant: 'warning',
        title: 'Invoice not found',
        message: formatFriendlyApiErrorMessage(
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
      message: formatFriendlyApiErrorMessage(
        error,
        'Unable to load the sales invoice.'
      ),
      showRetry: isRetryableApiError(error),
    };
  }

  return {
    testId: 'invoice-load-error',
    variant: 'danger',
    title: 'Could not load sales invoice',
    message: formatTransportErrorMessage(
      error,
      'An unexpected error occurred while loading this sales invoice.'
    ),
    showRetry: isRetryableApiError(error),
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
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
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
