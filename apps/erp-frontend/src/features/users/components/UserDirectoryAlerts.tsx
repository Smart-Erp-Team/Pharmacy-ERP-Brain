import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import type { DirectoryQueryStatus } from '../hooks/useUsersPageState';

export interface UserDirectoryAlertsProps {
  employeesDirectory?: DirectoryQueryStatus;
  branchesDirectory: DirectoryQueryStatus;
}

export function UserDirectoryAlerts({
  employeesDirectory,
  branchesDirectory,
}: UserDirectoryAlertsProps) {
  return (
    <>
      {employeesDirectory?.isError ? (
        <Alert
          variant="warning"
          title={
            employeesDirectory.errorFeedback?.title ?? 'Employees unavailable'
          }
          supportRef={employeesDirectory.errorFeedback?.supportRef}
        >
          <div className="flex items-center justify-between gap-3">
            <span>
              {employeesDirectory.errorFeedback?.message ??
                'Eligible employee options could not be loaded.'}
            </span>
            {employeesDirectory.errorFeedback?.isRetryable !== false ? (
              <Button
                variant="secondary"
                size="sm"
                onClick={employeesDirectory.onRetry}
                disabled={employeesDirectory.isRetrying}
                isLoading={employeesDirectory.isRetrying}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : null}

      {branchesDirectory.isError ? (
        <Alert
          variant="warning"
          title={
            branchesDirectory.errorFeedback?.title ?? 'Branches unavailable'
          }
          supportRef={branchesDirectory.errorFeedback?.supportRef}
        >
          <div className="flex items-center justify-between gap-3">
            <span>
              {branchesDirectory.errorFeedback?.message ??
                'Branch access options could not be loaded.'}
            </span>
            {branchesDirectory.errorFeedback?.isRetryable !== false ? (
              <Button
                variant="secondary"
                size="sm"
                onClick={branchesDirectory.onRetry}
                disabled={branchesDirectory.isRetrying}
                isLoading={branchesDirectory.isRetrying}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : null}
    </>
  );
}
