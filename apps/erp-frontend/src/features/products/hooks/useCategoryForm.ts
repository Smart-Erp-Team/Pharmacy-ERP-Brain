import { useId, useMemo, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import type { ProductCategory } from '../../../types/api';
import {
  applyCategoryFormApiError,
  catalogFormErrorFeedback,
} from '../schemas/catalogErrorMapper';
import {
  categoryDtoToFormValues,
  createCategoryFormSchema,
  DEFAULT_CATEGORY_FORM_VALUES,
  getEligibleParentCategories,
  toCategoryCreatePayload,
  toCategoryPatchPayload,
  type CategoryFormValues,
} from '../schemas/categorySchema';
import {
  useCreateCategoryMutation,
  usePatchCategoryMutation,
} from './useCatalogMutations';

export function buildEligibleParentOptions(
  editingCategoryId: string | null | undefined,
  categories: readonly ProductCategory[],
  currentParentId?: string | null
) {
  const eligible = getEligibleParentCategories(
    editingCategoryId,
    categories,
    currentParentId
  );
  const options = [
    { value: '', label: 'No parent category' },
    ...eligible.map((item) => ({
      value: item.category_id,
      label: item.is_active
        ? `${item.name} (${item.code})`
        : `${item.name} (${item.code}) — Inactive`,
    })),
  ];

  if (
    currentParentId &&
    !categories.some((item) => item.category_id === currentParentId)
  ) {
    options.push({
      value: currentParentId,
      label: 'Current parent category',
    });
  }

  return options;
}

export function useCategoryForm({
  category,
  categories,
  onClose,
}: {
  category: ProductCategory | null;
  categories: readonly ProductCategory[];
  onClose: () => void;
}) {
  const isEdit = category !== null;
  const formId = useId();
  const createMutation = useCreateCategoryMutation();
  const patchMutation = usePatchCategoryMutation();
  const isPending = createMutation.isPending || patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const schema = useMemo(
    () => createCategoryFormSchema(category?.category_id ?? null, categories),
    [category?.category_id, categories]
  );

  const parentOptions = useMemo(
    () =>
      buildEligibleParentOptions(
        category?.category_id ?? null,
        categories,
        category?.parent_category_id
      ),
    [categories, category?.category_id, category?.parent_category_id]
  );

  const rawDefaults = category
    ? categoryDtoToFormValues(category)
    : DEFAULT_CATEGORY_FORM_VALUES;
  const defaultValues: CategoryFormValues =
    rawDefaults.parent_category_id &&
    !parentOptions.some((opt) => opt.value === rawDefaults.parent_category_id)
      ? { ...rawDefaults, parent_category_id: '' }
      : rawDefaults;

  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isDirty },
  } = useForm<CategoryFormValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues,
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    if (isPending || (isEdit && !isDirty)) return;
    setSubmitError(null);
    try {
      if (category) {
        const payload = toCategoryPatchPayload(values, category);
        const updated = await patchMutation.mutateAsync({
          categoryId: category.category_id,
          payload,
        });
        const retainedFields: string[] = [];
        if (payload.parent_category_id === null && updated.parent_category_id) {
          retainedFields.push('parent category');
        }
        if (payload.description === null && updated.description) {
          retainedFields.push('description');
        }
        if (retainedFields.length > 0) {
          toast.info(
            `Category "${updated.name}" updated, but the server kept existing values for: ${retainedFields.join(', ')}.`
          );
        } else {
          toast.success(`Category "${updated.name}" updated`);
        }
      } else {
        await createMutation.mutateAsync({
          payload: toCategoryCreatePayload(values),
        });
        toast.success(`Category "${values.name.trim()}" created`);
      }
      onClose();
    } catch (error) {
      const formError = applyCategoryFormApiError(error, setError);
      if (formError) {
        setSubmitError(
          catalogFormErrorFeedback(error, formError, 'Could not save category')
        );
      }
    }
  });

  return {
    isEdit,
    formId,
    isPending,
    submitError,
    parentOptions,
    register,
    control,
    errors,
    isDirty,
    handleClose,
    handleFormSubmit,
  };
}
