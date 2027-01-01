import type { FieldErrors, UseFormRegister } from 'react-hook-form';
import { Input } from '../../../components/ui/Input';
import type { CreateProductFormValues } from '../schemas/productSchema';

export interface ProductSubUnitCodesSectionProps {
  disabled: boolean;
  hasStrip: boolean;
  hasTablet: boolean;
  register: UseFormRegister<CreateProductFormValues>;
  errors: FieldErrors<CreateProductFormValues>;
}

export function ProductSubUnitCodesSection({
  disabled,
  hasStrip,
  hasTablet,
  register,
  errors,
}: ProductSubUnitCodesSectionProps) {
  const hasCodeOrNameErrors = Boolean(
    errors.main_uom?.uom_code ||
    errors.main_uom?.display_name ||
    errors.strip_uom?.uom_code ||
    errors.strip_uom?.display_name ||
    errors.tablet_uom?.uom_code ||
    errors.tablet_uom?.display_name
  );

  return (
    <details
      open={hasCodeOrNameErrors || undefined}
      className="text-body-sm text-text-secondary"
    >
      <summary className="hover:text-text focus-visible:ring-primary/40 w-fit cursor-pointer rounded-sm font-medium focus-visible:ring-2 focus-visible:outline-none">
        Customize unit codes
      </summary>
      <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-2">
        <Input
          label="Main unit code"
          maxLength={20}
          disabled={disabled}
          error={errors.main_uom?.uom_code?.message}
          {...register('main_uom.uom_code')}
        />
        <Input
          label="Main unit name"
          maxLength={50}
          disabled={disabled}
          error={errors.main_uom?.display_name?.message}
          {...register('main_uom.display_name')}
        />
        {hasStrip ? (
          <>
            <Input
              label="Strip unit code"
              maxLength={20}
              disabled={disabled}
              error={errors.strip_uom?.uom_code?.message}
              {...register('strip_uom.uom_code')}
            />
            <Input
              label="Strip unit name"
              maxLength={50}
              disabled={disabled}
              error={errors.strip_uom?.display_name?.message}
              {...register('strip_uom.display_name')}
            />
          </>
        ) : null}
        {hasTablet ? (
          <>
            <Input
              label="Tablet unit code"
              maxLength={20}
              disabled={disabled}
              error={errors.tablet_uom?.uom_code?.message}
              {...register('tablet_uom.uom_code')}
            />
            <Input
              label="Tablet unit name"
              maxLength={50}
              disabled={disabled}
              error={errors.tablet_uom?.display_name?.message}
              {...register('tablet_uom.display_name')}
            />
          </>
        ) : null}
      </div>
    </details>
  );
}
