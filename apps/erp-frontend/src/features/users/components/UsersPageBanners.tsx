import { Alert } from '../../../components/ui/Alert';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';

export interface UsersPageBannersProps {
  readonly canWrite: boolean;
  readonly isOrgAdmin: boolean;
  readonly missingEmployeesError: ErrorFeedback | null;
  readonly isRetryingMissingEmployees: boolean;
  readonly onRetryMissingEmployees: () => void;
}

export function UsersPageBanners({
  canWrite,
  isOrgAdmin,
  missingEmployeesError,
  isRetryingMissingEmployees,
  onRetryMissingEmployees,
}: UsersPageBannersProps) {
  return (
    <>
      {!canWrite ? (
        <Alert variant="info" title="Read-only mode">
          User account changes require Central Office.
        </Alert>
      ) : !isOrgAdmin ? (
        <Alert variant="info" title="Assigned branch administration">
          You can manage Pharmacist and Cashier accounts within your assigned
          branches. Admin and organization-wide (All branches) accounts are
          read-only.
        </Alert>
      ) : null}
      {missingEmployeesError ? (
        <ErrorAlert
          title={
            missingEmployeesError.title ??
            'Some employee details could not be loaded'
          }
          error={missingEmployeesError}
          isRetrying={isRetryingMissingEmployees}
          onRetry={
            missingEmployeesError.isRetryable === false
              ? undefined
              : onRetryMissingEmployees
          }
        />
      ) : null}
    </>
  );
}
