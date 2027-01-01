import type { Control, FieldErrors, UseFormRegister } from 'react-hook-form';
import { AddressFields } from '../../../components/ui/AddressFields';
import { Alert } from '../../../components/ui/Alert';
import { Input } from '../../../components/ui/Input';
import { Select, type SelectOption } from '../../../components/ui/Select';
import { buildEmployeeAddressRegistrations } from '../hooks/useEmployeeForm';
import {
  getTodayIsoDate,
  type EmployeeFormValues,
} from '../schemas/employeeSchema';
import { EmployeeFormStatusSection } from './EmployeeFormStatusSection';

export interface EmployeeFormFieldsProps {
  isEdit: boolean;
  canEditBranch: boolean;
  isBranchDisabled: boolean;
  branchOptions: readonly SelectOption[];
  initialIsActive: boolean;
  protectionReason?: string | null;
  disabled: boolean;
  register: UseFormRegister<EmployeeFormValues>;
  control: Control<EmployeeFormValues>;
  errors: FieldErrors<EmployeeFormValues>;
}

const IMMUTABLE_BRANCH_HINT = 'Home branch changes require Central Office.';
const IMMUTABLE_EMP_NO_HINT =
  'Employee number cannot be changed after creation.';

export function EmployeeFormFields({
  isEdit,
  canEditBranch,
  isBranchDisabled,
  branchOptions,
  initialIsActive,
  protectionReason = null,
  disabled,
  register,
  control,
  errors,
}: EmployeeFormFieldsProps) {
  return (
    <>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Select
          label="Home branch"
          options={branchOptions}
          required
          data-autofocus={!isEdit ? '' : undefined}
          disabled={disabled || isBranchDisabled}
          hint={isEdit && !canEditBranch ? IMMUTABLE_BRANCH_HINT : undefined}
          error={errors.branch_id?.message}
          {...register('branch_id')}
        />
        <Input
          label="Employee number"
          placeholder="e.g. EMP-001"
          maxLength={30}
          required
          disabled={isEdit || disabled}
          hint={
            isEdit ? IMMUTABLE_EMP_NO_HINT : 'Unique within the organization'
          }
          error={errors.employee_no?.message}
          {...register('employee_no')}
        />
        <Input
          label="Full name"
          placeholder="e.g. Sara Hassan"
          maxLength={150}
          required
          data-autofocus={isEdit ? '' : undefined}
          disabled={disabled}
          error={errors.full_name?.message}
          {...register('full_name')}
        />
        <Input
          label="Job title"
          placeholder="e.g. Pharmacist"
          maxLength={80}
          required
          disabled={disabled}
          error={errors.job_title?.message}
          {...register('job_title')}
        />
        <Input
          type="email"
          label="Email (optional)"
          placeholder="name@pharmacy.com"
          maxLength={254}
          disabled={disabled}
          error={errors.email?.message}
          {...register('email')}
        />
        <Input
          type="tel"
          label="Phone (optional)"
          placeholder="+20 100 000 0000"
          maxLength={30}
          disabled={disabled}
          error={errors.phone?.message}
          {...register('phone')}
        />
        <div className="sm:col-span-2">
          <Input
            type="date"
            label="Hire date"
            required
            max={getTodayIsoDate()}
            disabled={isEdit || disabled}
            hint={
              isEdit ? 'Hire date cannot be changed after creation.' : undefined
            }
            error={errors.hired_on?.message}
            {...register('hired_on')}
          />
        </div>
      </div>

      {isEdit && canEditBranch ? (
        <Alert variant="info">
          Transferring home branch automatically updates the linked user&apos;s
          branch assignment and signs them out.
        </Alert>
      ) : null}

      <div className="border-border border-t pt-4">
        <AddressFields
          registrations={buildEmployeeAddressRegistrations(register)}
          errors={errors.address}
          disabled={disabled}
        />
      </div>

      {isEdit ? (
        <div className="border-border border-t pt-4">
          <EmployeeFormStatusSection
            initialIsActive={initialIsActive}
            protectionReason={protectionReason}
            error={errors.is_active?.message}
            disabled={disabled}
            control={control}
          />
        </div>
      ) : null}
    </>
  );
}
