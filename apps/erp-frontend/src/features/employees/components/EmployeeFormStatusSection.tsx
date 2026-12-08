import { Controller, useWatch, type Control } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Toggle } from '../../../components/ui/Toggle';
import type { EmployeeFormValues } from '../schemas/employeeSchema';

export interface EmployeeFormStatusSectionProps {
  initialIsActive: boolean;
  disabled: boolean;
  control: Control<EmployeeFormValues>;
}

export function EmployeeFormStatusSection({
  initialIsActive,
  disabled,
  control,
}: EmployeeFormStatusSectionProps) {
  const watchedIsActive = useWatch({ control, name: 'is_active' });
  const isReactivating = !initialIsActive && watchedIsActive;

  return (
    <>
      <Controller
        name="is_active"
        control={control}
        render={({ field }) => (
          <Toggle
            label="Active employee"
            description="Inactive employees remain in historical records and cannot be assigned active operations."
            checked={field.value}
            onChange={field.onChange}
            disabled={disabled}
          />
        )}
      />

      {isReactivating ? (
        <Alert variant="info">
          Re-activating this employee will not automatically re-enable their
          linked login account. Re-enable login access on User Accounts if
          needed.
        </Alert>
      ) : null}
    </>
  );
}
