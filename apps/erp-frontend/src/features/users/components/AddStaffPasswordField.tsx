import { Eye, EyeOff, KeyRound } from 'lucide-react';
import { useState } from 'react';
import type { UseFormReturn } from 'react-hook-form';
import { useWatch } from 'react-hook-form';
import { Button } from '../../../components/ui/Button';
import { CopyButton } from '../../../components/ui/CopyButton';
import { Input } from '../../../components/ui/Input';
import {
  generateStrongPassword,
  type StaffLoginStepValues,
} from '../schemas/staffWizardSchema';
import { MIN_PASSWORD_LENGTH } from '../schemas/userSchema';

export interface AddStaffPasswordFieldProps {
  readonly form: UseFormReturn<StaffLoginStepValues>;
  readonly disabled: boolean;
}

export function AddStaffPasswordField({
  form,
  disabled,
}: AddStaffPasswordFieldProps) {
  const [showPassword, setShowPassword] = useState(false);
  const password = useWatch({ control: form.control, name: 'password' });

  const handleGenerate = () => {
    const generated = generateStrongPassword(16);
    form.setValue('password', generated, {
      shouldDirty: true,
      shouldValidate: true,
    });
    setShowPassword(true);
  };

  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-end gap-2">
        <div className="min-w-[220px] flex-1">
          <Input
            type={showPassword ? 'text' : 'password'}
            label="Password"
            placeholder={`Minimum ${MIN_PASSWORD_LENGTH} characters`}
            autoComplete="new-password"
            disabled={disabled}
            error={form.formState.errors.password?.message}
            {...form.register('password')}
          />
        </div>
        <Button
          type="button"
          variant="ghost"
          size="icon"
          aria-label={showPassword ? 'Hide password' : 'Show password'}
          aria-pressed={showPassword}
          onClick={() => setShowPassword((prev) => !prev)}
          leadingIcon={
            showPassword ? (
              <EyeOff className="h-4 w-4" aria-hidden="true" />
            ) : (
              <Eye className="h-4 w-4" aria-hidden="true" />
            )
          }
        />
        <CopyButton
          value={password}
          label="Generated password"
          disabled={!password}
        />
      </div>
      <div>
        <Button
          type="button"
          variant="secondary"
          size="sm"
          disabled={disabled}
          leadingIcon={<KeyRound className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={handleGenerate}
        >
          Generate strong password
        </Button>
      </div>
    </div>
  );
}
