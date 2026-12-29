import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { useEffect, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { SelectOption } from '../../../components/ui/Select';
import { useAllBranchesQuery, type Branch } from '../../../features/branches';
import { useAuth } from '../../../hooks/useAuth';
import type { Product, ReorderRule } from '../../../types/api';
import { useUpsertReorderRuleMutation } from './useCatalogMutations';
import { useReorderRuleQuery } from './useCatalogQueries';
import {
  applyReorderRuleFormApiError,
  catalogFormErrorFeedback,
} from '../schemas/catalogErrorMapper';
import {
  reorderRuleDtoToFormValues,
  reorderRuleFormSchema,
  toUpsertReorderRulePayload,
  type ReorderRuleFormValues,
} from '../schemas/uomReorderSchema';

const optVal = (o: SelectOption | undefined) =>
  typeof o === 'string' ? o : (o?.value ?? '');

const optLabel = (o: SelectOption | undefined) =>
  typeof o === 'string' ? o : (o?.label ?? '');

export function useBranchReorderTab(
  productId: string,
  parentCanWrite = true,
  initialBranchId?: string | null
) {
  const {
    hasAnyRole,
    can,
    runtime,
    currentUser,
    activeBranchId,
    canAccessBranch,
  } = useAuth();
  const canRead =
    hasAnyRole(['Admin', 'Pharmacist', 'Cashier']) && can('inventory:read');
  const canWrite =
    parentCanWrite &&
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:read') &&
    can('inventory:write') &&
    runtime === 'Cloud';
  const branchesQ = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead }
  );
  const loaded: readonly Branch[] = branchesQ.data ?? [];
  const options: readonly SelectOption[] = loaded
    .filter((b) => canAccessBranch(b.branch_id))
    .map((b) => ({
      value: b.branch_id,
      label: `${b.branch_code} — ${b.name}`,
    }));
  const normalizedInitial = initialBranchId?.trim() ?? '';
  const [selection, setSelection] = useState<{
    seed: string;
    branchId: string;
  } | null>(null);
  const preferredId =
    selection?.seed === normalizedInitial
      ? selection.branchId
      : normalizedInitial;
  const branchId = options.some((o) => optVal(o) === preferredId)
    ? preferredId
    : activeBranchId && options.some((o) => optVal(o) === activeBranchId)
      ? activeBranchId
      : optVal(options[0]);
  const branchLabel =
    optLabel(options.find((o) => optVal(o) === branchId)) || null;
  const setSelectedId = (nextBranchId: string) => {
    setSelection({ seed: normalizedInitial, branchId: nextBranchId });
  };
  const ruleQ = useReorderRuleQuery(branchId, productId, { enabled: canRead });

  return {
    canRead,
    canWrite,
    runtime,
    currentUser,
    branchesQ,
    options,
    branchId,
    branchLabel,
    setSelectedId,
    ruleQ,
  };
}

export function useReorderRuleForm(
  branchId: string,
  product: Product,
  rule: ReorderRule | null,
  canWrite: boolean
) {
  const upsertMut = useUpsertReorderRuleMutation();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const {
    register,
    control,
    handleSubmit,
    setError,
    clearErrors,
    setValue,
    reset,
    formState: { errors, isDirty },
  } = useForm<ReorderRuleFormValues>({
    resolver: zodResolver(reorderRuleFormSchema),
    mode: 'onTouched',
    defaultValues: reorderRuleDtoToFormValues(rule),
  });
  const isActive = useWatch({ control, name: 'is_active' });
  const reorderPoint = useWatch({ control, name: 'reorder_point_base' });
  const reorderQty = useWatch({ control, name: 'reorder_quantity_base' });
  const maxQty = useWatch({ control, name: 'max_quantity_base' });
  const ruleUpdatedAt = rule?.updated_at ?? null;

  useEffect(() => {
    if (!isDirty) {
      reset(reorderRuleDtoToFormValues(rule));
    }
  }, [isDirty, reset, rule, ruleUpdatedAt]);

  const setActive = (next: boolean) => {
    setValue('is_active', next, {
      shouldDirty: true,
      shouldValidate: true,
    });
    clearErrors('is_active');
  };

  const onSubmit = handleSubmit(async (values) => {
    if (!canWrite || upsertMut.isPending || !isDirty) return;
    setSubmitError(null);
    try {
      const saved = await upsertMut.mutateAsync({
        branchId,
        productId: product.product_id,
        payload: toUpsertReorderRulePayload(values),
      });
      reset(reorderRuleDtoToFormValues(saved));
      toast.success(`Reorder rule saved for ${product.name}`);
    } catch (error) {
      const msg = applyReorderRuleFormApiError(error, setError);
      if (msg) {
        setSubmitError(
          catalogFormErrorFeedback(error, msg, 'Could not save reorder rule')
        );
      }
    }
  });

  return {
    isPending: upsertMut.isPending,
    isDirty,
    submitError,
    errors,
    isActive,
    watchedValues: {
      reorder_point_base: reorderPoint,
      reorder_quantity_base: reorderQty,
      max_quantity_base: maxQty,
    },
    register,
    setActive,
    onSubmit,
  };
}
