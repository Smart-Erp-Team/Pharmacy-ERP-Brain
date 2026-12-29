import { useCallback, useId, useRef, useState, type FormEvent } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import type { Product, ProductCategory, ProductUom } from '../../../types/api';
import {
  applyCreateProductFormApiError,
  applyEditProductFormApiError,
  catalogFormErrorFeedback,
} from '../schemas/catalogErrorMapper';
import {
  createProductFormSchema,
  DEFAULT_CREATE_PRODUCT_FORM_VALUES,
  editProductFormSchema,
  productDtoToEditFormValues,
  toCreateProductPayload,
  toProductPatchPayload,
  type CreateProductFormValues,
  type EditProductFormValues,
} from '../schemas/productSchema';
import {
  resolveMainUnitPresetName,
  suggestSkuFromName,
} from '../schemas/productUnitMath';
import {
  useCreateProductMutation,
  usePatchProductMutation,
} from './useCatalogMutations';
import { useProductBarcodeField } from './useProductBarcodeField';

export const EDIT_PRODUCT_TEXT_FIELDS = [
  {
    name: 'name',
    label: 'Product name',
    placeholder: 'Panadol 500mg Tablets',
    maxLength: 180,
    type: 'text',
    required: true,
  },
  {
    name: 'generic_name',
    label: 'Generic name (optional)',
    placeholder: 'Paracetamol 500mg',
    maxLength: 180,
    type: 'text',
  },
  {
    name: 'brand_name',
    label: 'Brand name (optional)',
    placeholder: 'Panadol',
    maxLength: 180,
    type: 'text',
  },
  {
    name: 'tax_percent',
    label: 'Tax rate (%)',
    placeholder: '14',
    type: 'text',
    inputMode: 'decimal' as const,
    required: true,
    hint: 'Percentage 0–100 (e.g. 14 for 14% VAT)',
  },
  {
    name: 'expiry_alert_days',
    label: 'Expiry alert days',
    placeholder: '30',
    type: 'text',
    inputMode: 'numeric' as const,
    required: true,
    hint: 'Whole days between 0 and 3650',
  },
] as const;

export const EDIT_PRODUCT_TOGGLE_FIELDS = [
  {
    name: 'lot_tracking_required',
    label: 'Lot tracking required',
    description: 'The same usage restrictions as the base unit apply.',
  },
  {
    name: 'is_active',
    label: 'Active product',
    description: 'Inactive products are hidden from active POS lookups.',
  },
] as const;

export interface ProductCategoryOptionsConfig {
  includeInactive?: boolean;
  emptyLabel: string;
  currentCategoryId?: string;
}

export function buildProductCategoryOptions(
  categories: readonly ProductCategory[],
  {
    includeInactive = false,
    emptyLabel,
    currentCategoryId,
  }: ProductCategoryOptionsConfig
) {
  const visible = categories
    .filter(
      (category) =>
        includeInactive ||
        category.is_active ||
        (currentCategoryId !== undefined &&
          category.category_id === currentCategoryId)
    )
    .slice()
    .sort((a, b) => a.name.localeCompare(b.name));

  const options = [
    { value: '', label: emptyLabel },
    ...visible.map((category) => ({
      value: category.category_id,
      label: category.is_active ? category.name : `${category.name} (Inactive)`,
    })),
  ];

  if (
    currentCategoryId &&
    !options.some((option) => option.value === currentCategoryId)
  ) {
    options.push({
      value: currentCategoryId,
      label: 'Category unavailable',
    });
  }

  return options;
}

export function buildEligibleBaseUomOptions(
  uoms: readonly ProductUom[],
  currentBaseUomCode: string
) {
  const eligible = uoms.filter(
    (u) => u.is_active && u.conversion_to_base === 1
  );
  const options = eligible.map((u) => ({
    value: u.uom_code,
    label: `${u.uom_code} — ${u.display_name}`,
  }));

  if (
    currentBaseUomCode &&
    !options.some((opt) => opt.value === currentBaseUomCode)
  ) {
    const matched = uoms.find((u) => u.uom_code === currentBaseUomCode);
    options.unshift({
      value: currentBaseUomCode,
      label: matched
        ? `${matched.uom_code} — ${matched.display_name}${matched.is_active ? '' : ' (Inactive)'}`
        : currentBaseUomCode,
    });
  }

  return options;
}

export function useCreateProductForm({ onClose }: { onClose: () => void }) {
  const formId = useId();
  const createMutation = useCreateProductMutation();
  const isPending = createMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const skuManuallyEditedRef = useRef(false);

  const {
    register,
    control,
    handleSubmit,
    setError,
    setValue,
    getValues,
    clearErrors,
    reset,
    formState: { errors },
  } = useForm<CreateProductFormValues>({
    resolver: zodResolver(createProductFormSchema),
    mode: 'onTouched',
    defaultValues: DEFAULT_CREATE_PRODUCT_FORM_VALUES,
  });

  const setBarcodeValue = useCallback(
    (nextBarcode: string) => {
      setValue('barcode', nextBarcode, {
        shouldDirty: true,
        shouldValidate: true,
      });
      if (!skuManuallyEditedRef.current) {
        const currentName = getValues('name');
        const currentSku = getValues('sku').trim();
        if (
          currentName.trim() &&
          (!currentSku || currentSku.startsWith('MED-'))
        ) {
          const suggested = suggestSkuFromName(currentName, nextBarcode);
          if (suggested) {
            setValue('sku', suggested, { shouldDirty: true });
          }
        }
      }
    },
    [getValues, setValue]
  );

  const handleLotTrackingDetected = useCallback((): boolean => {
    if (getValues('lot_tracking_required')) {
      return false;
    }
    setValue('lot_tracking_required', true, {
      shouldDirty: true,
      shouldValidate: true,
    });
    return true;
  }, [getValues, setValue]);

  const barcodeField = useProductBarcodeField({
    mode: 'create',
    setBarcodeValue,
    onLotTrackingDetected: handleLotTrackingDetected,
  });

  const handleClose = () => {
    if (isPending) return;
    skuManuallyEditedRef.current = false;
    barcodeField.clearFeedback();
    reset(DEFAULT_CREATE_PRODUCT_FORM_VALUES);
    setSubmitError(null);
    onClose();
  };

  const handleNameChange = (nextName: string) => {
    if (skuManuallyEditedRef.current) return;
    const suggested = suggestSkuFromName(nextName, getValues('barcode'));
    setValue('sku', suggested, { shouldDirty: Boolean(suggested) });
    if (suggested) {
      clearErrors('sku');
    }
  };

  const handleSkuManualEdit = () => {
    skuManuallyEditedRef.current = true;
  };

  const handleMainUnitChange = (nextCode: string) => {
    setValue('main_uom.uom_code', nextCode, {
      shouldDirty: true,
      shouldValidate: true,
    });
    setValue('main_uom.display_name', resolveMainUnitPresetName(nextCode), {
      shouldDirty: true,
      shouldValidate: true,
    });
  };

  const handleSellableForUnit = (
    uomKey: 'main_uom' | 'strip_uom' | 'tablet_uom',
    nextSellable: boolean
  ) => {
    setValue(`${uomKey}.is_sellable`, nextSellable, {
      shouldDirty: true,
      shouldValidate: true,
    });
    if (!nextSellable) {
      setValue(`${uomKey}.sale_unit_price`, '', { shouldDirty: true });
      clearErrors(`${uomKey}.sale_unit_price`);
    }
  };

  const handleHasStripToggle = (nextHasStrip: boolean) => {
    setValue('has_strip', nextHasStrip, {
      shouldDirty: true,
      shouldValidate: false,
    });
    if (!nextHasStrip) {
      clearErrors(['strips_per_main', 'strip_uom']);
    }
  };

  const handleHasTabletToggle = (nextHasTablet: boolean) => {
    setValue('has_tablet', nextHasTablet, {
      shouldDirty: true,
      shouldValidate: false,
    });
    if (!nextHasTablet) {
      clearErrors(['tablets_per_parent', 'tablet_uom']);
    }
  };

  const handleFormSubmit = (event: FormEvent<HTMLFormElement>) => {
    void handleSubmit(async (values) => {
      if (isPending) return;
      setSubmitError(null);
      try {
        await createMutation.mutateAsync({
          payload: toCreateProductPayload(values),
        });
        toast.success(`Medicine "${values.name.trim()}" added`);
        barcodeField.clearFeedback();
        reset(DEFAULT_CREATE_PRODUCT_FORM_VALUES);
        setSubmitError(null);
        skuManuallyEditedRef.current = false;
        onClose();
      } catch (error) {
        const formError = applyCreateProductFormApiError(error, setError, {
          includeStrip: values.has_strip,
          includeTablet: values.has_tablet,
        });
        if (formError) {
          setSubmitError(
            catalogFormErrorFeedback(error, formError, 'Could not add medicine')
          );
        }
      }
    })(event);
  };

  return {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    handleClose,
    handleNameChange,
    handleSkuManualEdit,
    handleMainUnitChange,
    handleSellableForUnit,
    handleHasStripToggle,
    handleHasTabletToggle,
    handleFormSubmit,
    barcodeField,
  };
}

export function useEditProductForm({
  product,
  onClose,
}: {
  product: Product;
  onClose: () => void;
}) {
  const formId = useId();
  const patchMutation = usePatchProductMutation();
  const isPending = patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const {
    register,
    control,
    handleSubmit,
    setError,
    setValue,
    formState: { errors, isDirty },
  } = useForm<EditProductFormValues>({
    resolver: zodResolver(editProductFormSchema),
    mode: 'onTouched',
    defaultValues: productDtoToEditFormValues(product),
  });

  const setBarcodeValue = useCallback(
    (nextBarcode: string) => {
      setValue('barcode', nextBarcode, {
        shouldDirty: true,
        shouldValidate: true,
      });
    },
    [setValue]
  );

  const barcodeField = useProductBarcodeField({
    mode: 'edit',
    currentProductId: product.product_id,
    setBarcodeValue,
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    if (isPending || !isDirty) return;
    setSubmitError(null);
    const payload = toProductPatchPayload(values, product);
    if (Object.keys(payload).length === 0) {
      onClose();
      return;
    }
    try {
      const updated = await patchMutation.mutateAsync({
        productId: product.product_id,
        payload,
      });
      const retainedFields: string[] = [];
      if (payload.barcode === null && updated.barcode) {
        retainedFields.push('barcode');
      }
      if (payload.generic_name === null && updated.generic_name) {
        retainedFields.push('generic name');
      }
      if (payload.brand_name === null && updated.brand_name) {
        retainedFields.push('brand name');
      }
      if (retainedFields.length > 0) {
        toast.info(
          `Product updated, but the server kept existing values for: ${retainedFields.join(', ')}.`
        );
      } else {
        toast.success(`Product "${updated.name}" updated`);
      }
      onClose();
    } catch (error) {
      const formError = applyEditProductFormApiError(error, setError);
      if (formError) {
        setSubmitError(
          catalogFormErrorFeedback(error, formError, 'Could not update product')
        );
      }
    }
  });

  return {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    isDirty,
    handleClose,
    handleFormSubmit,
    barcodeField,
  };
}
