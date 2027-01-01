import {
  Controller,
  useWatch,
  type Control,
  type FieldErrors,
  type UseFormRegister,
} from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Input } from '../../../../components/ui/Input';
import { Select, type SelectOption } from '../../../../components/ui/Select';
import { Toggle } from '../../../../components/ui/Toggle';
import {
  REASON_CODE_MAX_LENGTH,
  RETURN_REASON_OPTIONS,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';
import { EligibleApproverSelect } from './EligibleApproverSelect';

export interface ReturnFormMetadataFieldsProps {
  branchId: string;
  control: Control<SalesReturnFormValues>;
  register: UseFormRegister<SalesReturnFormValues>;
  errors: FieldErrors<SalesReturnFormValues>;
  disabled: boolean;
  canIssueCashRefund?: boolean;
}

const REASON_SELECT_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select a return reason...' },
  ...RETURN_REASON_OPTIONS,
];

export function ReturnFormMetadataFields({
  branchId,
  control,
  register,
  errors,
  disabled,
  canIssueCashRefund = true,
}: ReturnFormMetadataFieldsProps) {
  const [issueCashRefund, reasonChoice, customReason] = useWatch({
    control,
    name: ['issue_cash_refund', 'reason_code', 'custom_reason'],
  });
  const isOtherReason = reasonChoice === 'OTHER';
  const customReasonLength = (customReason ?? '').length;

  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
        <div className="flex flex-col gap-3">
          <Controller
            control={control}
            name="reason_code"
            render={({ field }) => (
              <Select
                ref={field.ref}
                label="Return reason"
                required
                name={field.name}
                options={REASON_SELECT_OPTIONS}
                value={field.value}
                disabled={disabled}
                onBlur={field.onBlur}
                onChange={(event) => field.onChange(event.target.value)}
                hint="Required. Choose a standard reason or Other."
                error={errors.reason_code?.message}
              />
            )}
          />

          {isOtherReason ? (
            <div className="flex flex-col gap-1">
              <Input
                label="Custom reason"
                placeholder="Enter custom return reason"
                maxLength={REASON_CODE_MAX_LENGTH}
                required
                disabled={disabled}
                error={errors.custom_reason?.message}
                {...register('custom_reason')}
              />
              <div className="flex justify-end">
                <span
                  aria-live="polite"
                  className="text-body-sm text-text-muted"
                >
                  {customReasonLength}/{REASON_CODE_MAX_LENGTH}
                </span>
              </div>
            </div>
          ) : null}
        </div>

        <Controller
          control={control}
          name="approved_by_employee_id"
          render={({ field }) => (
            <EligibleApproverSelect
              branchId={branchId}
              value={field.value}
              onChange={(selectedId) => field.onChange(selectedId ?? '')}
              onBlur={field.onBlur}
              disabled={disabled}
              error={errors.approved_by_employee_id?.message}
            />
          )}
        />
      </div>

      <div className="border-border bg-background/50 flex flex-col gap-3 rounded-md border p-3">
        <Controller
          control={control}
          name="issue_cash_refund"
          render={({ field }) => (
            <Toggle
              label="Issue cash refund now"
              checked={canIssueCashRefund && field.value}
              disabled={disabled || !canIssueCashRefund}
              description={
                !canIssueCashRefund
                  ? 'No remaining refundable cash balance on this invoice.'
                  : field.value
                    ? 'Pays out a cash refund immediately using the exact refund total.'
                    : 'Saves the return as pending refund so cash can be paid later.'
              }
              onChange={(checked) => field.onChange(checked)}
            />
          )}
        />

        {errors.issue_cash_refund?.message ? (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {errors.issue_cash_refund.message}
          </p>
        ) : null}

        {!issueCashRefund ? (
          <Alert variant="warning" title="Cash refund will stay pending">
            Returned items will update stock immediately, and this return will
            remain pending until cash is refunded.
          </Alert>
        ) : null}
      </div>
    </div>
  );
}
