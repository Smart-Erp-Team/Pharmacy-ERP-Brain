import type { ErpStage } from '../../../types/api';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { Skeleton } from '../../../components/ui/Skeleton';

type StageStatusProps =
  | { pending: true }
  | {
      pending: false;
      minStage: ErpStage;
      isStageTooLow: boolean;
      isRetryable?: boolean;
      homePath: string;
      alertTitle: string;
      alertMessage: string;
      supportRef?: string;
      isFetching: boolean;
      onRetry: () => void;
    };

export function StageStatusPage(props: StageStatusProps) {
  if (props.pending) {
    return (
      <div
        role="status"
        aria-live="polite"
        data-testid="stage-gate-loading"
        className="flex min-h-[55vh] items-center justify-center p-6"
      >
        <Card className="w-full max-w-lg">
          <div className="flex flex-col gap-4 p-6">
            <p className="text-body-sm text-text-secondary font-medium">
              Checking available features...
            </p>
            <Skeleton className="h-5 w-2/3" />
            <Skeleton className="h-16 w-full" />
            <div className="flex justify-end gap-2">
              <Skeleton className="h-9 w-24" />
              <Skeleton className="h-9 w-28" />
            </div>
          </div>
        </Card>
      </div>
    );
  }

  const { homePath, alertTitle, alertMessage, isFetching, onRetry } = props;
  const showRetry = props.isRetryable ?? !props.isStageTooLow;
  return (
    <div
      data-testid="stage-gate-unavailable"
      className="flex min-h-[55vh] items-center justify-center p-6"
    >
      <Card className="w-full max-w-lg">
        <CardHeader
          title={
            import.meta.env.DEV
              ? `Stage ${props.minStage} unavailable`
              : 'Feature unavailable'
          }
          description="This feature requires capabilities that are not currently available on the connected server."
        />
        <div className="flex flex-col gap-4 p-5">
          <Alert
            variant={props.isStageTooLow ? 'warning' : 'danger'}
            title={alertTitle}
            supportRef={props.supportRef}
          >
            {alertMessage}
          </Alert>
          <div className="flex flex-wrap items-center justify-end gap-2">
            <Link
              to={homePath}
              className={buttonVariants({
                variant: showRetry ? 'secondary' : 'primary',
              })}
            >
              Back to overview
            </Link>
            {showRetry ? (
              <Button
                variant="primary"
                isLoading={isFetching}
                onClick={onRetry}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </div>
      </Card>
    </div>
  );
}
