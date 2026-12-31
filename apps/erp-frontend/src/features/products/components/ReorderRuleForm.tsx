import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Input } from '../../../components/ui/Input';
import { Toggle } from '../../../components/ui/Toggle';
import type { Product, ReorderRule, RuntimeMode } from '../../../types/api';
import { useReorderRuleForm } from '../hooks/useReorderRuleForm';
import { formatReorderEquivalent } from '../schemas/productUnitMath';

export interface ReorderRuleFormProps {
  branchId: string;
  product: Product;
  rule: ReorderRule | null;
  canWrite: boolean;
  runtime: RuntimeMode | null;
}

const FIELDS = [
  { name: 'reorder_point_base', label: 'Reorder point', placeholder: '100' },
  {
    name: 'reorder_quantity_base',
    label: 'Reorder quantity',
    placeholder: '250',
  },
  {
    name: 'max_quantity_base',
    label: 'Maximum stock quantity',
    placeholder: 'Optional',
  },
] as const;

export function ReorderRuleForm({
  branchId,
  product,
  rule,
  canWrite,
  runtime,
}: ReorderRuleFormProps) {
  const {
    isPending,
    isDirty,
    submitError,
    errors,
    isActive,
    watchedValues,
    register,
    setActive,
    onSubmit,
  } = useReorderRuleForm(branchId, product, rule, canWrite);
  const disabled = !canWrite || isPending;

  return (
    <form onSubmit={onSubmit} className="flex flex-col gap-4" noValidate>
      {!canWrite ? (
        <Alert variant="info">
          {runtime === 'BranchLocal'
            ? 'Reorder levels can only be edited from Central Office.'
            : 'Read-only access — editing reorder levels requires Admin or Pharmacist inventory write access at Central Office.'}
          {rule === null
            ? ' · No reorder rule configured yet for this branch.'
            : ''}
        </Alert>
      ) : rule === null ? (
        <Alert variant="info">
          No reorder rule configured yet for this branch
        </Alert>
      ) : null}
      <ErrorAlert title="Could not save reorder rule" error={submitError} />
      <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
        {FIELDS.map((f) => {
          const equivalent = formatReorderEquivalent(
            watchedValues[f.name],
            product
          );
          const baseHint =
            f.name === 'max_quantity_base'
              ? `Optional cap in ${product.base_uom_code}`
              : `Base unit (${product.base_uom_code})`;
          return (
            <Input
              key={f.name}
              required={f.name !== 'max_quantity_base'}
              label={f.label}
              type="text"
              inputMode="decimal"
              className="tabular-nums"
              placeholder={f.placeholder}
              disabled={disabled}
              hint={equivalent ? `${baseHint} · ${equivalent}` : baseHint}
              error={errors[f.name]?.message}
              {...register(f.name)}
            />
          );
        })}
      </div>
      <div className="border-border bg-background/40 flex flex-col gap-1 rounded-md border p-3.5">
        <Toggle
          label="Active reorder rule"
          description="Reorder thresholds are configuration-only and never auto-create purchase orders."
          checked={isActive}
          disabled={disabled}
          onChange={setActive}
        />
        {errors.is_active?.message && (
          <p role="alert" className="text-body-sm text-danger font-medium">
            {errors.is_active.message}
          </p>
        )}
      </div>
      {canWrite && (
        <div className="flex justify-end">
          <Button
            type="submit"
            disabled={isPending || !isDirty}
            isLoading={isPending}
          >
            Save reorder rule
          </Button>
        </div>
      )}
    </form>
  );
}
