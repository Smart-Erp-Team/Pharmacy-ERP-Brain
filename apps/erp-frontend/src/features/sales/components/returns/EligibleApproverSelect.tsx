import { useId, useMemo } from 'react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { useEligibleReturnApproversQuery } from '../../hooks/useSalesReturns';
import { describeSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { ApproverComboboxField } from './ApproverComboboxField';
import { formatApproverOptionLabel } from './returnDisplay';

export interface EligibleApproverSelectProps {
  branchId: string;
  value: string | null | undefined;
  onChange: (selectedId: string | null) => void;
  onBlur?: () => void;
  disabled?: boolean;
  error?: string;
}

export function EligibleApproverSelect({
  branchId,
  value,
  onChange,
  onBlur,
  disabled = false,
  error,
}: EligibleApproverSelectProps) {
  const inputId = useId();
  const listboxId = `${inputId}-listbox`;
  const errorId = `${inputId}-error`;
  const hintId = `${inputId}-hint`;

  const approversQuery = useEligibleReturnApproversQuery(branchId);
  const approvers = useMemo(
    () => approversQuery.data ?? [],
    [approversQuery.data]
  );
  const selectedApprover = useMemo(
    () => approvers.find((item) => item.employee_id === value) ?? null,
    [approvers, value]
  );
  const selectedLabel = selectedApprover
    ? formatApproverOptionLabel(selectedApprover)
    : '';
  const approversError = approversQuery.isError
    ? describeSalesReturnQueryError(approversQuery.error, {
        fallbackTitle: 'Could not load eligible approvers',
        fallbackMessage: 'Unable to load eligible approvers for this branch.',
        resourceLabel: 'eligible approvers',
      })
    : null;

  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={inputId} className="text-body text-text font-semibold">
        Approved by (optional)
      </label>

      {approversQuery.isPending ? (
        <div role="status" aria-busy="true" className="flex flex-col gap-1">
          <Skeleton className="h-9 w-full" />
          <span className="text-body-sm text-text-muted">
            Loading eligible approvers...
          </span>
        </div>
      ) : approversError ? (
        <Alert
          supportRef={approversError.supportRef}
          variant="danger"
          title={approversError.title}
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>{approversError.message}</span>
            {approversError.isRetryable ? (
              <Button
                variant="secondary"
                disabled={disabled}
                onClick={() => void approversQuery.refetch()}
              >
                Retry
              </Button>
            ) : null}
          </div>
        </Alert>
      ) : approvers.length === 0 ? (
        <p className="border-border bg-background text-body-sm text-text-muted flex h-9 items-center rounded-sm border px-3">
          No other eligible approvers found for this branch
        </p>
      ) : (
        <ApproverComboboxField
          inputId={inputId}
          listboxId={listboxId}
          describedBy={error ? errorId : hintId}
          approvers={approvers}
          selectedLabel={selectedLabel}
          value={value}
          disabled={disabled}
          hasError={Boolean(error)}
          onChange={onChange}
          onBlur={onBlur}
        />
      )}

      {error ? (
        <p
          id={errorId}
          role="alert"
          className="text-body-sm text-danger font-medium"
        >
          {error}
        </p>
      ) : (
        <p id={hintId} className="text-body-sm text-text-muted">
          Optional. Active Admin or Pharmacist authorized for this branch.
        </p>
      )}
    </div>
  );
}
