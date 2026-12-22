import { Alert } from '../../../components/ui/Alert';
import { Toggle } from '../../../components/ui/Toggle';

export interface EditUserStatusFieldProps {
  isActive: boolean;
  disabled: boolean;
  isProtectedOrgAdmin?: boolean;
  isEmployeeInactive?: boolean;
  error?: string;
  onChange: (nextActive: boolean) => void;
}

export function EditUserStatusField({
  isActive,
  disabled,
  isProtectedOrgAdmin = false,
  isEmployeeInactive = false,
  error,
  onChange,
}: EditUserStatusFieldProps) {
  return (
    <div className="flex flex-col gap-2">
      <div
        title={
          isProtectedOrgAdmin
            ? 'Organization-wide Admin accounts cannot be deactivated.'
            : undefined
        }
      >
        <Toggle
          label="Active account"
          description="Inactive accounts cannot sign in while historical audit records remain intact."
          checked={isActive}
          onChange={onChange}
          disabled={disabled}
        />
      </div>
      {isProtectedOrgAdmin ? (
        <Alert variant="info" title="Protected account">
          Organization-wide Admin accounts cannot be deactivated.
        </Alert>
      ) : null}
      {isEmployeeInactive ? (
        <Alert variant="warning" title="Employee inactive">
          This user cannot sign in until their linked employee record is
          reactivated on the Employees page.
        </Alert>
      ) : null}
      {error ? (
        <p role="alert" className="text-body-sm text-danger font-medium">
          {error}
        </p>
      ) : null}
    </div>
  );
}
