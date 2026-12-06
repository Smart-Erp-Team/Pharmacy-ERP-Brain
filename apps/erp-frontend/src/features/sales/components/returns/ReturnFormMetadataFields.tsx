import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Input } from '../../../../components/ui/Input';
import { Toggle } from '../../../../components/ui/Toggle';
import {
  REASON_CODE_MAX_LENGTH,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';

export interface ReturnFormMetadataFieldsProps {
  control: Control<SalesReturnFormValues>;
  register: UseFormRegister<SalesReturnFormValues>;
  errors: FieldErrors<SalesReturnFormValues>;
  disabled: boolean;
}

export function ReturnFormMetadataFields({
  control,
  register,
  errors,
  disabled,
}: ReturnFormMetadataFieldsProps) {
  const issueCashRefund = useWatch({
    control,
    name: 'issue_cash_refund',
  });

  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
        <Input
          label="Reason code"
          placeholder="e.g. PATIENT_CHANGED_MIND or DAMAGED_SEAL"
          maxLength={REASON_CODE_MAX_LENGTH}
          required
          disabled={disabled}
          hint={`Required (1–${REASON_CODE_MAX_LENGTH} characters).`}
          error={errors.reason_code?.message}
          {...register('reason_code')}
        />

        <Input
          label="Approved by employee ID (optional)"
          placeholder="Optional approver UUID"
          disabled={disabled}
          hint="Optional. Must be a different active Admin or Pharmacist authorized for this branch."
          error={errors.approved_by_employee_id?.message}
          {...register('approved_by_employee_id')}
        />
      </div>

      <div className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-3">
        <Controller
          control={control}
          name="issue_cash_refund"
          render={({ field }) => (
            <Toggle
              label="Issue cash refund"
              checked={field.value}
              disabled={disabled}
              description={
                field.value
                  ? 'Issues a CASH refund immediately; the server calculates the exact refund amount.'
                  : 'No cash refund will be issued; refund status will be recorded as NOT_REFUNDED.'
              }
              onChange={(checked) => field.onChange(checked)}
            />
          )}
        />

        {!issueCashRefund ? (
          <Alert variant="warning" title="No cash refund will be issued">
            Stock return movements will still be posted according to each line
            disposition, and the return will be recorded with refund status
            NOT_REFUNDED.
          </Alert>
        ) : null}
      </div>
    </div>
  );
}
