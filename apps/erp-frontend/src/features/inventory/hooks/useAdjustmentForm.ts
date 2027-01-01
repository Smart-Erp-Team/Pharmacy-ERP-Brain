import {
  formatFriendlyApiErrorMessage,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
} from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { zodResolver } from '@hookform/resolvers/zod';
import {
  useFieldArray,
  useForm,
  useFormState,
  useWatch,
  type FieldErrors,
} from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type { SelectOption } from '../../../components/ui/Select';
import { useAuth } from '../../../hooks/useAuth';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { isAdjustmentsTxnType } from '../../../lib/api/catalogInventoryNormalizers';
import { ApiClientError } from '../../../lib/api/client';
import { pickDefaultStockUom } from '../../../lib/uomSelection';
import type {
  AdjustmentsTxnType,
  InventoryLocation,
  InventorySummary,
  InventoryTxn,
  StockBalance,
} from '../../../types/api';
import {
  useResolveBarcodeLookup,
  type Product,
  type ProductUom,
  type ResolvedBarcode,
} from '../../products';
import { getInventorySummary } from '../api/inventoryApi';
import {
  ADJUSTMENT_REASON_OTHER,
  createEmptyAdjustmentLine,
  createInventoryAdjustmentFormSchema,
  DEFAULT_ADJUSTMENT_FORM_VALUES,
  isValidAdjustmentReasonChoiceForType,
  toCreateInventoryAdjustmentPayload,
  type InventoryAdjustmentFormValues,
  type InventoryAdjustmentLineFormValues,
} from '../schemas/inventoryAdjustmentSchema';
import { formatIsoDate } from '../../../lib/dateUtils';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import {
  getBatchQualityLabel,
  getInventoryTxnTypeLabel,
  getLocationTypeLabel,
} from '../../../lib/formatters/enumLabels';
import type {
  AdjustmentTaskMode,
  CountCorrectionDirection,
} from '../components/AdjustmentTaskSelector';
import {
  applyAdjustmentFormApiError,
  inventoryFormErrorFeedback,
} from '../schemas/inventoryErrorMapper';
import {
  formatRoundedUnitCost,
  pickDefaultOpeningLocation,
  resolveScanAutoFillFromSummary,
} from './adjustmentLotHelpers';
import { inventoryKeys } from './inventoryKeys';
import { useCreateInventoryAdjustmentMutation } from './useInventoryMutations';
import {
  useAllInventoryLocationsQuery,
  useInventoryTransactionsQuery,
  useReversalEligibility,
} from './useInventoryQueries';

export interface UseAdjustmentFormOptions {
  branchId: string;
  initialReversalTxn?: InventoryTxn | null;
  onClearReversal?: () => void;
}

export interface AdjustmentScanFeedback {
  readonly supportRef?: string;
  readonly variant: 'success' | 'info' | 'warning' | 'danger';
  readonly message: string;
}

function buildScanFeedback(
  resolved: ResolvedBarcode,
  selectedUom: ProductUom | null
): AdjustmentScanFeedback {
  if (resolved.product === null) {
    return {
      variant: 'warning',
      message:
        'No medicine matched that barcode. Add it under Medicines on Central Office first.',
    };
  }

  if (resolved.matched_batch !== null) {
    return {
      variant: 'success',
      message: `Matched existing batch ${resolved.matched_batch.batch_number} (${getBatchQualityLabel(resolved.matched_batch.quality_status)}, expires ${formatIsoDate(resolved.matched_batch.expires_on, 'N/A')}) for ${resolved.product.name}.`,
    };
  }

  if (resolved.batch_number) {
    return {
      variant: 'info',
      message: `New batch ${resolved.batch_number} (expires ${formatIsoDate(resolved.expires_on, 'N/A')}) for ${resolved.product.name} — will be created when posted.`,
    };
  }

  const uomCode = selectedUom?.uom_code ?? resolved.product.base_uom_code;
  return {
    variant: 'success',
    message: `Selected ${resolved.product.name} (${uomCode}) from scanned barcode.`,
  };
}

export function isAdjustmentTxnType(
  value: string
): value is AdjustmentsTxnType {
  return isAdjustmentsTxnType(value);
}

export function buildLineProductOptions(
  products: readonly Product[],
  selectedId: string
): SelectOption[] {
  const options: SelectOption[] = [
    { value: '', label: 'Select product...' },
    ...products.map((product) => ({
      value: product.product_id,
      label: `${product.name} (${product.sku})`,
    })),
  ];
  if (selectedId && !products.some((item) => item.product_id === selectedId)) {
    options.push({
      value: selectedId,
      label: formatFallbackEntityLabel('product', selectedId).label,
    });
  }
  return options;
}

export function buildLineLocationOptions(
  locations: readonly InventoryLocation[],
  selectedId: string
): SelectOption[] {
  const options: SelectOption[] = [
    { value: '', label: 'Select location...' },
    ...locations.map((loc) => ({
      value: loc.location_id,
      label: `${loc.name} (${loc.location_code} · ${getLocationTypeLabel(loc.location_type)})`,
    })),
  ];
  if (selectedId && !locations.some((loc) => loc.location_id === selectedId)) {
    options.push({
      value: selectedId,
      label: 'Selected shelf',
    });
  }
  return options;
}

export function buildLineUomOptions(
  uoms: readonly ProductUom[],
  selectedProductId: string,
  selectedUomId: string
): SelectOption[] {
  const activeUoms = uoms.filter(
    (uom) => uom.is_active || uom.product_uom_id === selectedUomId
  );
  const options: SelectOption[] = [
    {
      value: '',
      label: selectedProductId ? 'Select UOM...' : 'Select product first',
    },
    ...activeUoms.map((uom) => ({
      value: uom.product_uom_id,
      label: uom.is_base
        ? `${uom.display_name} (${uom.uom_code}, base)`
        : `${uom.display_name} (${uom.uom_code})`,
    })),
  ];
  if (
    selectedUomId &&
    !activeUoms.some((uom) => uom.product_uom_id === selectedUomId)
  ) {
    options.push({
      value: selectedUomId,
      label: formatFallbackEntityLabel('unit', selectedUomId).label,
    });
  }
  return options;
}

export function buildAdjustmentLineFieldConfigs(params: {
  index: number;
  transactionType: AdjustmentsTxnType;
  disabled: boolean;
  products: readonly Product[];
  locations: readonly InventoryLocation[];
  productId: string;
  uomId: string;
  locationId: string;
  lineErrors?: FieldErrors<InventoryAdjustmentLineFormValues>;
  onProductChange: (index: number, productId: string) => void;
}) {
  const {
    index,
    transactionType,
    disabled,
    products,
    locations,
    productId,
    uomId,
    locationId,
    lineErrors,
    onProductChange,
  } = params;

  const selectedProduct = products.find((p) => p.product_id === productId);
  const isNonLot = selectedProduct?.lot_tracking_required === false;
  const isLotTracked = selectedProduct?.lot_tracking_required === true;
  const uoms = selectedProduct?.uoms ?? [];
  const showUnitCost =
    transactionType === 'OPENING_BALANCE' ||
    transactionType === 'ADJUSTMENT_IN';

  const selectFields = [
    {
      name: `lines.${index}.product_id` as const,
      label: 'Product',
      options: buildLineProductOptions(products, productId),
      isDisabled: disabled,
      hint: undefined,
      error: lineErrors?.product_id?.message,
      onValueChange: (value: string) => onProductChange(index, value),
    },
    {
      name: `lines.${index}.product_uom_id` as const,
      label: 'Unit of measure',
      options: buildLineUomOptions(uoms, productId, uomId),
      isDisabled: disabled || !productId,
      hint: undefined,
      error: lineErrors?.product_uom_id?.message,
      onValueChange: undefined,
    },
    {
      name: `lines.${index}.location_id` as const,
      label: 'Location',
      options: buildLineLocationOptions(locations, locationId),
      isDisabled: disabled,
      hint: undefined,
      error: lineErrors?.location_id?.message,
      onValueChange: undefined,
    },
  ];

  const baseInputs = [
    {
      name: `lines.${index}.batch_number` as const,
      label: 'Batch number',
      type: 'text' as const,
      inputMode: undefined,
      maxLength: 80,
      placeholder: isNonLot ? 'NON-LOT' : 'e.g. MEDCARE-LOT-2601',
      isRequired: isLotTracked,
      isDisabled: disabled || isNonLot,
      hint: isNonLot
        ? 'Non-lot product (automatic NON-LOT batch)'
        : isLotTracked
          ? 'Required for lot-tracked product (cannot be NON-LOT)'
          : undefined,
      error: lineErrors?.batch_number?.message,
    },
    {
      name: `lines.${index}.manufactured_on` as const,
      label: 'Manufactured date',
      type: 'date' as const,
      inputMode: undefined,
      maxLength: undefined,
      placeholder: undefined,
      isRequired: false,
      isDisabled: disabled || isNonLot,
      hint: undefined,
      error: lineErrors?.manufactured_on?.message,
    },
    {
      name: `lines.${index}.expires_on` as const,
      label: 'Expiry date',
      type: 'date' as const,
      inputMode: undefined,
      maxLength: undefined,
      placeholder: undefined,
      isRequired: isLotTracked,
      isDisabled: disabled || isNonLot,
      hint: isLotTracked ? 'Required for lot-tracked product' : undefined,
      error: lineErrors?.expires_on?.message,
    },
    {
      name: `lines.${index}.entered_qty` as const,
      label: 'Quantity',
      type: 'text' as const,
      inputMode: 'decimal' as const,
      maxLength: undefined,
      placeholder: 'e.g. 10',
      isRequired: true,
      isDisabled: disabled,
      hint: selectedProduct
        ? `Entered in selected UOM (base: ${selectedProduct.base_uom_code})`
        : undefined,
      error: lineErrors?.entered_qty?.message,
    },
  ];

  const inputFields = showUnitCost
    ? [
        ...baseInputs,
        {
          name: `lines.${index}.unit_cost_entered` as const,
          label: 'Unit cost',
          type: 'text' as const,
          inputMode: 'decimal' as const,
          maxLength: undefined,
          placeholder: '0.00',
          isRequired: true,
          isDisabled: disabled,
          hint: 'Cost per unit you are adding',
          error: lineErrors?.unit_cost_entered?.message,
        },
      ]
    : baseInputs;

  return { selectFields, inputFields };
}

function buildReversalFormValues(
  targetTxn: InventoryTxn
): InventoryAdjustmentFormValues {
  return {
    transaction_type: 'REVERSAL',
    reason_code: '',
    custom_reason: '',
    note: '',
    reverses_inventory_txn_id: targetTxn.inventory_txn_id,
    lines: [createEmptyAdjustmentLine()],
  };
}

export function useAdjustmentForm({
  branchId,
  initialReversalTxn = null,
  onClearReversal,
}: UseAdjustmentFormOptions) {
  const { hasAnyRole, can, runtime, canAccessBranch } = useAuth();
  const canAccessTab =
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:read') &&
    (!branchId || canAccessBranch(branchId));
  const isBranchLocalRuntime = runtime === 'BranchLocal';
  const canWriteAdjustments =
    isBranchLocalRuntime && canAccessTab && can('inventory:write');
  const shouldLoadLookups = canAccessTab && isBranchLocalRuntime;

  const locationsQuery = useAllInventoryLocationsQuery(
    { branch_id: branchId, include_inactive: false },
    { enabled: shouldLoadLookups }
  );
  const queryClient = useQueryClient();

  const createMutation = useCreateInventoryAdjustmentMutation();
  const { resolve: resolveBarcodeLookup, isResolving: isResolvingBarcode } =
    useResolveBarcodeLookup();

  const [selectedProductsById, setSelectedProductsById] = useState<
    ReadonlyMap<string, Product>
  >(() => new Map());
  const [taskMode, setTaskMode] = useState<AdjustmentTaskMode>('add_stock');
  const [isOpeningStock, setIsOpeningStock] = useState(false);
  const [countDirection, setCountDirection] =
    useState<CountCorrectionDirection>('extra');

  const [prevBranchId, setPrevBranchId] = useState(branchId);
  const [prevReversalId, setPrevReversalId] = useState<string | null>(
    initialReversalTxn?.inventory_txn_id ?? null
  );
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const [scanFeedback, setScanFeedback] =
    useState<AdjustmentScanFeedback | null>(null);
  const [manualBarcode, setManualBarcode] = useState('');
  const [scanResetGeneration, setScanResetGeneration] = useState(0);
  const [queuedScans, setQueuedScans] = useState(0);

  const incomingReversalId =
    initialReversalTxn && initialReversalTxn.branch_id === branchId
      ? initialReversalTxn.inventory_txn_id
      : null;

  if (branchId !== prevBranchId) {
    setPrevBranchId(branchId);
    setSubmitError(null);
    setScanFeedback(null);
    setManualBarcode('');
    setSelectedProductsById(new Map());
    setTaskMode('add_stock');
    setIsOpeningStock(false);
    setCountDirection('extra');
  }
  if (incomingReversalId !== prevReversalId) {
    setPrevReversalId(incomingReversalId);
    if (incomingReversalId) {
      setSubmitError(null);
      setScanFeedback(null);
      setManualBarcode('');
    }
  }

  const productsById = selectedProductsById;
  const products = useMemo(
    () => Array.from(productsById.values()),
    [productsById]
  );
  const pinProduct = useCallback((product: Product) => {
    setSelectedProductsById((prev) => {
      if (prev.get(product.product_id) === product) {
        return prev;
      }
      const next = new Map(prev);
      next.set(product.product_id, product);
      return next;
    });
  }, []);
  const adjustmentSchema = useMemo(
    () => createInventoryAdjustmentFormSchema(productsById),
    [productsById]
  );

  const initialDefaults =
    initialReversalTxn && initialReversalTxn.branch_id === branchId
      ? buildReversalFormValues(initialReversalTxn)
      : DEFAULT_ADJUSTMENT_FORM_VALUES;

  const {
    control,
    handleSubmit,
    setError,
    clearErrors,
    setValue,
    getValues,
    reset,
  } = useForm<InventoryAdjustmentFormValues>({
    resolver: zodResolver(adjustmentSchema),
    defaultValues: initialDefaults,
    mode: 'onTouched',
  });

  const { errors, isDirty } = useFormState({ control });

  const { fields, append, remove, replace } = useFieldArray({
    control,
    name: 'lines',
  });

  const appliedBranchRef = useRef(branchId);
  const appliedReversalIdRef = useRef<string | null>(incomingReversalId);
  const barcodeInputRef = useRef<HTMLInputElement | null>(null);
  const scanSessionRef = useRef(0);
  const hardwareScanHandledRef = useRef(false);
  const scanQueueRef = useRef<Promise<void>>(Promise.resolve());

  useEffect(() => {
    scanSessionRef.current += 1;
  }, [scanResetGeneration]);

  useEffect(() => {
    return () => {
      scanSessionRef.current += 1;
    };
  }, []);

  useEffect(() => {
    if (appliedBranchRef.current !== branchId) {
      appliedBranchRef.current = branchId;
      appliedReversalIdRef.current = null;
      scanSessionRef.current += 1;
      reset(DEFAULT_ADJUSTMENT_FORM_VALUES);
    }
    if (
      incomingReversalId &&
      appliedReversalIdRef.current !== incomingReversalId &&
      initialReversalTxn
    ) {
      appliedReversalIdRef.current = incomingReversalId;
      scanSessionRef.current += 1;
      reset(buildReversalFormValues(initialReversalTxn));
    } else if (!incomingReversalId) {
      appliedReversalIdRef.current = null;
    }
  }, [branchId, incomingReversalId, initialReversalTxn, reset]);

  const watchedTxnType = useWatch({ control, name: 'transaction_type' });
  const transactionType: AdjustmentsTxnType = watchedTxnType ?? 'ADJUSTMENT_IN';
  const reversesTxnId =
    useWatch({ control, name: 'reverses_inventory_txn_id' }) ?? '';

  const locations = useMemo(
    () => locationsQuery.data ?? [],
    [locationsQuery.data]
  );
  const loadTargets =
    shouldLoadLookups && canWriteAdjustments && transactionType === 'REVERSAL';
  const openingTargetsQuery = useInventoryTransactionsQuery(
    { branch_id: branchId, type: 'OPENING_BALANCE', page: 1, page_size: 100 },
    { enabled: loadTargets }
  );
  const adjInTargetsQuery = useInventoryTransactionsQuery(
    { branch_id: branchId, type: 'ADJUSTMENT_IN', page: 1, page_size: 100 },
    { enabled: loadTargets }
  );
  const adjOutTargetsQuery = useInventoryTransactionsQuery(
    { branch_id: branchId, type: 'ADJUSTMENT_OUT', page: 1, page_size: 100 },
    { enabled: loadTargets }
  );
  const targetQueries = [
    openingTargetsQuery,
    adjInTargetsQuery,
    adjOutTargetsQuery,
  ];
  const {
    query: reversalsQuery,
    canReverse,
    isTruncated: reversalsTruncated,
  } = useReversalEligibility(branchId, loadTargets);
  const openingItems = openingTargetsQuery.data?.items;
  const adjInItems = adjInTargetsQuery.data?.items;
  const adjOutItems = adjOutTargetsQuery.data?.items;
  const recent = useMemo(() => {
    const byId = new Map<string, InventoryTxn>();
    for (const items of [openingItems, adjInItems, adjOutItems]) {
      for (const txn of items ?? []) {
        byId.set(txn.inventory_txn_id, txn);
      }
    }
    return [...byId.values()].sort((a, b) =>
      (b.posted_at ?? '').localeCompare(a.posted_at ?? '')
    );
  }, [openingItems, adjInItems, adjOutItems]);
  const candidates =
    initialReversalTxn &&
    !recent.some(
      (txn) => txn.inventory_txn_id === initialReversalTxn.inventory_txn_id
    )
      ? [initialReversalTxn, ...recent]
      : recent;
  const reversibleTransactions = candidates.filter(canReverse);

  const isSubmittingForm = createMutation.isPending;
  const isScanBusy = isResolvingBarcode || queuedScans > 0;
  const isFormDisabled =
    !canWriteAdjustments || isSubmittingForm || !branchId.trim();

  const handleTransactionTypeChange = (nextType: AdjustmentsTxnType) => {
    if (isFormDisabled) {
      return;
    }
    setSubmitError(null);
    const currentReason = getValues('reason_code');
    if (!isValidAdjustmentReasonChoiceForType(nextType, currentReason)) {
      setValue('reason_code', '', { shouldDirty: true });
      setValue('custom_reason', '', { shouldDirty: true });
      clearErrors(['reason_code', 'custom_reason']);
    }
    setValue('transaction_type', nextType, {
      shouldDirty: true,
      shouldValidate: true,
    });
    if (nextType !== 'REVERSAL') {
      setValue('reverses_inventory_txn_id', '', { shouldDirty: true });
      clearErrors('reverses_inventory_txn_id');
      onClearReversal?.();
      if (getValues('lines').length === 0) {
        replace([createEmptyAdjustmentLine()]);
      }
    }
    if (nextType === 'ADJUSTMENT_OUT' || nextType === 'REVERSAL') {
      const currentLines = getValues('lines');
      for (let index = 0; index < currentLines.length; index += 1) {
        setValue(`lines.${index}.unit_cost_entered`, '', { shouldDirty: true });
        clearErrors(`lines.${index}.unit_cost_entered`);
      }
    }
    if (nextType === 'REVERSAL') {
      scanSessionRef.current += 1;
      setScanFeedback(null);
      setManualBarcode('');
      clearErrors(['reason_code', 'custom_reason', 'lines']);
    }
  };

  const handleReasonChoiceChange = (nextChoice: string) => {
    if (isFormDisabled) {
      return;
    }
    setValue('reason_code', nextChoice, {
      shouldDirty: true,
      shouldValidate: true,
    });
    clearErrors('reason_code');
    if (nextChoice !== ADJUSTMENT_REASON_OTHER) {
      setValue('custom_reason', '', { shouldDirty: true });
      clearErrors('custom_reason');
    }
  };

  const handleReversalTargetChange = (nextTxnId: string) => {
    if (isFormDisabled) {
      return;
    }
    setSubmitError(null);
    setValue('reverses_inventory_txn_id', nextTxnId, {
      shouldDirty: true,
      shouldValidate: true,
    });
    clearErrors('reverses_inventory_txn_id');
    if (!nextTxnId) {
      onClearReversal?.();
    }
  };

  const handleSelectTask = (mode: AdjustmentTaskMode) => {
    if (isFormDisabled) {
      return;
    }
    setTaskMode(mode);
    if (mode === 'add_stock') {
      const nextType: AdjustmentsTxnType = isOpeningStock
        ? 'OPENING_BALANCE'
        : 'ADJUSTMENT_IN';
      handleTransactionTypeChange(nextType);
      if (isOpeningStock) {
        setValue('reason_code', 'INITIAL_COUNT', {
          shouldDirty: true,
          shouldValidate: true,
        });
        clearErrors(['reason_code', 'custom_reason']);
      }
    } else if (mode === 'count_correction') {
      const isExtra = countDirection === 'extra';
      handleTransactionTypeChange(isExtra ? 'ADJUSTMENT_IN' : 'ADJUSTMENT_OUT');
      setValue(
        'reason_code',
        isExtra ? 'CYCLE_COUNT_SURPLUS' : 'CYCLE_COUNT_SHORTAGE',
        { shouldDirty: true, shouldValidate: true }
      );
      setValue('custom_reason', '', { shouldDirty: true });
      clearErrors(['reason_code', 'custom_reason']);
    } else {
      handleTransactionTypeChange('ADJUSTMENT_OUT');
      const currentReason = getValues('reason_code');
      if (
        currentReason === 'CYCLE_COUNT_SHORTAGE' ||
        currentReason === 'ANNUAL_COUNT_SHORTAGE' ||
        currentReason === 'BRANCH_TRANSFER_OUT' ||
        currentReason === 'DATA_ENTRY_CORRECTION_OUT'
      ) {
        setValue('reason_code', '', { shouldDirty: true });
        clearErrors('reason_code');
      }
    }
  };

  const handleToggleOpeningStock = (checked: boolean) => {
    if (isFormDisabled) {
      return;
    }
    setIsOpeningStock(checked);
    const nextType: AdjustmentsTxnType = checked
      ? 'OPENING_BALANCE'
      : 'ADJUSTMENT_IN';
    handleTransactionTypeChange(nextType);
    if (checked) {
      setValue('reason_code', 'INITIAL_COUNT', {
        shouldDirty: true,
        shouldValidate: true,
      });
      setValue('custom_reason', '', { shouldDirty: true });
      clearErrors(['reason_code', 'custom_reason']);
    } else {
      setValue('reason_code', '', { shouldDirty: true });
      clearErrors(['reason_code', 'custom_reason']);
    }
  };

  const handleSelectCountDirection = (direction: CountCorrectionDirection) => {
    if (isFormDisabled) {
      return;
    }
    setCountDirection(direction);
    const isExtra = direction === 'extra';
    handleTransactionTypeChange(isExtra ? 'ADJUSTMENT_IN' : 'ADJUSTMENT_OUT');
    setValue(
      'reason_code',
      isExtra ? 'CYCLE_COUNT_SURPLUS' : 'CYCLE_COUNT_SHORTAGE',
      { shouldDirty: true, shouldValidate: true }
    );
    setValue('custom_reason', '', { shouldDirty: true });
    clearErrors(['reason_code', 'custom_reason']);
  };

  const handleExitReversal = () => {
    setTaskMode('add_stock');
    setIsOpeningStock(false);
    handleTransactionTypeChange('ADJUSTMENT_IN');
  };

  const handleLineProductChange = (
    index: number,
    nextProduct: Product | null
  ) => {
    if (isFormDisabled) {
      return;
    }
    const nextProductId = nextProduct?.product_id ?? '';
    setValue(`lines.${index}.product_id`, nextProductId, {
      shouldDirty: true,
      shouldValidate: true,
    });
    clearErrors([
      `lines.${index}.product_id`,
      `lines.${index}.batch_number`,
      `lines.${index}.manufactured_on`,
      `lines.${index}.expires_on`,
      `lines.${index}.unit_cost_entered`,
    ]);
    // Unconditionally clear lot and cost fields on every product switch.
    setValue(`lines.${index}.batch_number`, '', { shouldDirty: true });
    setValue(`lines.${index}.manufactured_on`, '', { shouldDirty: true });
    setValue(`lines.${index}.expires_on`, '', { shouldDirty: true });
    setValue(`lines.${index}.unit_cost_entered`, '', { shouldDirty: true });

    if (!nextProduct) {
      setValue(`lines.${index}.product_uom_id`, '', { shouldDirty: true });
      clearErrors(`lines.${index}.product_uom_id`);
      return;
    }

    pinProduct(nextProduct);

    const defaultUom = pickDefaultStockUom(nextProduct.uoms);
    setValue(
      `lines.${index}.product_uom_id`,
      defaultUom?.product_uom_id ?? '',
      {
        shouldDirty: true,
        shouldValidate: Boolean(defaultUom),
      }
    );
    if (defaultUom) {
      clearErrors(`lines.${index}.product_uom_id`);
    }

    const currentTxnType = getValues('transaction_type');
    if (
      (currentTxnType === 'OPENING_BALANCE' ||
        currentTxnType === 'ADJUSTMENT_IN') &&
      !getValues(`lines.${index}.location_id`).trim()
    ) {
      const defaultLoc = pickDefaultOpeningLocation(locations);
      if (defaultLoc) {
        setValue(`lines.${index}.location_id`, defaultLoc.location_id, {
          shouldDirty: true,
          shouldValidate: true,
        });
        clearErrors(`lines.${index}.location_id`);
      }
    }
  };

  const handleSelectLot = useCallback(
    (index: number, lot: StockBalance | null, isAutoSelect = false) => {
      if (isFormDisabled) {
        return;
      }
      const currentTxnType = getValues('transaction_type');
      const dirtyFlag = !isAutoSelect;
      if (!lot) {
        if (currentTxnType === 'ADJUSTMENT_OUT') {
          setValue(`lines.${index}.location_id`, '', { shouldDirty: true });
        }
        setValue(`lines.${index}.batch_number`, '', { shouldDirty: true });
        setValue(`lines.${index}.manufactured_on`, '', { shouldDirty: true });
        setValue(`lines.${index}.expires_on`, '', { shouldDirty: true });
        clearErrors([
          `lines.${index}.location_id`,
          `lines.${index}.batch_number`,
          `lines.${index}.manufactured_on`,
          `lines.${index}.expires_on`,
        ]);
        return;
      }

      const productId = getValues(`lines.${index}.product_id`);
      const product = productsById.get(productId);
      const isNonLot = product?.lot_tracking_required === false;

      setValue(`lines.${index}.location_id`, lot.location_id, {
        shouldDirty: dirtyFlag,
        shouldValidate: dirtyFlag,
      });
      clearErrors(`lines.${index}.location_id`);

      if (isNonLot) {
        setValue(`lines.${index}.batch_number`, '', { shouldDirty: dirtyFlag });
        setValue(`lines.${index}.manufactured_on`, '', {
          shouldDirty: dirtyFlag,
        });
        setValue(`lines.${index}.expires_on`, '', { shouldDirty: dirtyFlag });
      } else {
        setValue(`lines.${index}.batch_number`, lot.batch_number, {
          shouldDirty: dirtyFlag,
          shouldValidate: dirtyFlag,
        });
        setValue(`lines.${index}.manufactured_on`, lot.manufactured_on ?? '', {
          shouldDirty: dirtyFlag,
        });
        setValue(`lines.${index}.expires_on`, lot.expires_on ?? '', {
          shouldDirty: dirtyFlag,
          shouldValidate: dirtyFlag && Boolean(lot.expires_on),
        });
      }
      clearErrors([
        `lines.${index}.batch_number`,
        `lines.${index}.manufactured_on`,
        `lines.${index}.expires_on`,
      ]);

      if (
        currentTxnType === 'ADJUSTMENT_IN' &&
        !getValues(`lines.${index}.unit_cost_entered`).trim() &&
        Number.isFinite(lot.average_unit_cost)
      ) {
        const uomId = getValues(`lines.${index}.product_uom_id`);
        const selectedUom = product?.uoms.find(
          (uom) => uom.product_uom_id === uomId
        );
        const scaledCost = formatRoundedUnitCost(
          lot.average_unit_cost,
          selectedUom?.conversion_to_base ?? 1
        );
        setValue(`lines.${index}.unit_cost_entered`, scaledCost, {
          shouldDirty: dirtyFlag,
          shouldValidate: dirtyFlag,
        });
        clearErrors(`lines.${index}.unit_cost_entered`);
      }
    },
    [clearErrors, getValues, isFormDisabled, productsById, setValue]
  );

  const resetForm = () => {
    scanSessionRef.current += 1;
    setSubmitError(null);
    setScanFeedback(null);
    setManualBarcode('');
    setSelectedProductsById(new Map());
    setTaskMode('add_stock');
    setIsOpeningStock(false);
    setCountDirection('extra');
    reset(DEFAULT_ADJUSTMENT_FORM_VALUES);
    onClearReversal?.();
  };

  const handleAddLine = () => {
    if (isFormDisabled) {
      return;
    }
    append(createEmptyAdjustmentLine());
  };

  const handleRemoveLine = (index: number) => {
    if (isFormDisabled || fields.length <= 1) {
      return;
    }
    remove(index);
  };

  const submitAdjustmentValues = async (
    values: InventoryAdjustmentFormValues
  ) => {
    if (isFormDisabled || isScanBusy) {
      return;
    }
    setSubmitError(null);
    if (
      values.transaction_type === 'REVERSAL' &&
      !reversibleTransactions.some(
        (txn) => txn.inventory_txn_id === values.reverses_inventory_txn_id
      )
    ) {
      setError('reverses_inventory_txn_id', {
        type: 'validate',
        message: 'Select an eligible posted transaction.',
      });
      return;
    }
    try {
      const created = await createMutation.mutateAsync({
        payload: toCreateInventoryAdjustmentPayload(values, branchId),
      });
      setScanResetGeneration((gen) => gen + 1);
      setScanFeedback(null);
      setManualBarcode('');
      setSelectedProductsById(new Map());
      setTaskMode('add_stock');
      setIsOpeningStock(false);
      setCountDirection('extra');
      reset(DEFAULT_ADJUSTMENT_FORM_VALUES);
      onClearReversal?.();
      toast.success(
        `Saved ${created.transaction_no} (${getInventoryTxnTypeLabel(created.transaction_type)})`
      );
    } catch (error: unknown) {
      if (
        values.transaction_type === 'REVERSAL' &&
        error instanceof ApiClientError &&
        error.status === 409 &&
        error.code === 'INVALID_STATE_TRANSITION'
      ) {
        handleReversalTargetChange('');
        await queryClient.invalidateQueries({
          queryKey: inventoryKeys.transactionLists(),
        });
      }
      const nonLotLineIndices = new Set<number>();
      values.lines.forEach((line, idx) => {
        const product = productsById.get(line.product_id.trim());
        if (product?.lot_tracking_required === false) {
          nonLotLineIndices.add(idx);
        }
      });
      const bannerMessage = applyAdjustmentFormApiError(
        error,
        setError,
        values.transaction_type,
        values.reason_code.trim() === ADJUSTMENT_REASON_OTHER,
        {
          lineCount: values.lines.length,
          nonLotLineIndices,
        }
      );
      if (bannerMessage) {
        setSubmitError(
          inventoryFormErrorFeedback(
            error,
            bannerMessage,
            'Could not save stock update'
          )
        );
      }
    }
  };

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    // Cancel any in-flight barcode resolutions synchronously before posting.
    scanSessionRef.current += 1;
    return handleSubmit(submitAdjustmentValues)(event);
  };

  const targetsLoading = loadTargets && targetQueries.some((q) => q.isLoading);
  const targetsError = loadTargets
    ? (targetQueries.find((q) => q.isError)?.error ?? null)
    : null;
  const hasTargetsError = loadTargets && targetQueries.some((q) => q.isError);

  const isLoadingLookups =
    locationsQuery.isLoading ||
    targetsLoading ||
    (loadTargets && reversalsQuery.isFetching);
  const lookupsError =
    locationsQuery.error ??
    targetsError ??
    (loadTargets ? reversalsQuery.error : null) ??
    null;
  const hasLookupsError =
    locationsQuery.isError ||
    hasTargetsError ||
    (loadTargets && reversalsQuery.isError);

  const isScannerEnabled =
    canWriteAdjustments &&
    transactionType !== 'REVERSAL' &&
    !isFormDisabled &&
    !isLoadingLookups &&
    !hasLookupsError;

  const applyResolvedBarcode = (
    resolved: ResolvedBarcode,
    summary: InventorySummary | null = null
  ) => {
    if (resolved.product === null) {
      setScanFeedback(buildScanFeedback(resolved, null));
      return;
    }

    pinProduct(resolved.product);
    const currentTxnType = getValues('transaction_type');
    const selectedUom = pickDefaultStockUom(resolved.product.uoms);
    const defaultUomId = selectedUom?.product_uom_id ?? '';
    const isLotTracked = resolved.product.lot_tracking_required;
    const nextBatchNumber = isLotTracked
      ? (resolved.batch_number ?? resolved.matched_batch?.batch_number ?? '')
      : '';
    const nextExpiresOn = isLotTracked
      ? (resolved.expires_on ?? resolved.matched_batch?.expires_on ?? '')
      : '';
    const nextManufacturedOn = isLotTracked
      ? (resolved.matched_batch?.manufactured_on ?? '')
      : '';

    const currentLines = getValues('lines');
    const blankIndex = currentLines.findIndex(
      (line) => !line.product_id.trim()
    );

    const targetIndex = blankIndex >= 0 ? blankIndex : currentLines.length;
    if (blankIndex === -1) {
      append(createEmptyAdjustmentLine());
    }

    setValue(`lines.${targetIndex}.product_id`, resolved.product.product_id, {
      shouldDirty: true,
      shouldValidate: true,
    });
    clearErrors(`lines.${targetIndex}.product_id`);

    setValue(`lines.${targetIndex}.product_uom_id`, defaultUomId, {
      shouldDirty: true,
      shouldValidate: Boolean(defaultUomId),
    });
    if (defaultUomId) {
      clearErrors(`lines.${targetIndex}.product_uom_id`);
    }

    clearErrors([
      `lines.${targetIndex}.batch_number`,
      `lines.${targetIndex}.manufactured_on`,
      `lines.${targetIndex}.expires_on`,
    ]);

    if (isLotTracked) {
      setValue(`lines.${targetIndex}.batch_number`, nextBatchNumber, {
        shouldDirty: true,
        shouldValidate: Boolean(nextBatchNumber),
      });
      setValue(`lines.${targetIndex}.manufactured_on`, nextManufacturedOn, {
        shouldDirty: true,
        shouldValidate: Boolean(nextManufacturedOn),
      });
      setValue(`lines.${targetIndex}.expires_on`, nextExpiresOn, {
        shouldDirty: true,
        shouldValidate: Boolean(nextExpiresOn),
      });
    } else {
      setValue(`lines.${targetIndex}.batch_number`, '', {
        shouldDirty: true,
      });
      setValue(`lines.${targetIndex}.manufactured_on`, '', {
        shouldDirty: true,
      });
      setValue(`lines.${targetIndex}.expires_on`, '', {
        shouldDirty: true,
      });
    }

    if (
      summary &&
      (currentTxnType === 'ADJUSTMENT_IN' ||
        currentTxnType === 'ADJUSTMENT_OUT')
    ) {
      const suggestion = resolveScanAutoFillFromSummary({
        summary,
        transactionType: currentTxnType,
        batchNumber: nextBatchNumber,
        expiresOn: nextExpiresOn,
        isLotTracked,
        locations,
        conversionToBase: selectedUom?.conversion_to_base ?? 1,
      });
      if (
        suggestion.locationId &&
        !getValues(`lines.${targetIndex}.location_id`).trim()
      ) {
        setValue(`lines.${targetIndex}.location_id`, suggestion.locationId, {
          shouldDirty: true,
          shouldValidate: true,
        });
        clearErrors(`lines.${targetIndex}.location_id`);
      }
      if (
        currentTxnType === 'ADJUSTMENT_IN' &&
        suggestion.unitCostEntered !== null &&
        !getValues(`lines.${targetIndex}.unit_cost_entered`).trim()
      ) {
        setValue(
          `lines.${targetIndex}.unit_cost_entered`,
          suggestion.unitCostEntered,
          {
            shouldDirty: true,
            shouldValidate: true,
          }
        );
        clearErrors(`lines.${targetIndex}.unit_cost_entered`);
      }
    }

    if (
      (currentTxnType === 'OPENING_BALANCE' ||
        currentTxnType === 'ADJUSTMENT_IN') &&
      !getValues(`lines.${targetIndex}.location_id`).trim()
    ) {
      const openingLocation = pickDefaultOpeningLocation(locations);
      if (openingLocation) {
        setValue(
          `lines.${targetIndex}.location_id`,
          openingLocation.location_id,
          {
            shouldDirty: true,
            shouldValidate: true,
          }
        );
        clearErrors(`lines.${targetIndex}.location_id`);
      }
    }

    setScanFeedback(buildScanFeedback(resolved, selectedUom));
  };

  const handleBarcodeResolve = (rawCode: string): Promise<void> => {
    const trimmed = rawCode.trim();
    if (!trimmed || !isScannerEnabled) {
      return Promise.resolve();
    }

    const session = scanSessionRef.current;
    setQueuedScans((count) => count + 1);
    const nextRun = scanQueueRef.current.then(async () => {
      if (scanSessionRef.current !== session) {
        return;
      }
      try {
        const resolved = await resolveBarcodeLookup({
          code: trimmed,
          branch_id: branchId,
        });
        if (scanSessionRef.current !== session) {
          return;
        }
        let summary: InventorySummary | null = null;
        const currentTxnType = getValues('transaction_type');
        if (
          resolved.product !== null &&
          (currentTxnType === 'ADJUSTMENT_IN' ||
            currentTxnType === 'ADJUSTMENT_OUT')
        ) {
          try {
            const productId = resolved.product.product_id;
            summary = await queryClient.fetchQuery({
              queryKey: inventoryKeys.summary({
                branch_id: branchId,
                product_id: productId,
              }),
              queryFn: () =>
                getInventorySummary({
                  branch_id: branchId,
                  product_id: productId,
                }),
            });
          } catch {
            // Keep barcode auto-fill working even if summary lookup fails.
            summary = null;
          }
          if (scanSessionRef.current !== session) {
            return;
          }
        }
        applyResolvedBarcode(resolved, summary);
      } catch (error: unknown) {
        if (scanSessionRef.current !== session) {
          return;
        }
        const message =
          error instanceof ApiClientError && error.code === 'FORBIDDEN_BRANCH'
            ? formatFriendlyApiErrorMessage(
                error,
                'You do not have access to look up barcodes for this branch.'
              )
            : error instanceof ApiClientError &&
                (error.code === 'FORBIDDEN' || error.status === 403)
              ? formatFriendlyApiErrorMessage(
                  error,
                  'You do not have permission to look up barcodes.'
                )
              : error instanceof ApiClientError &&
                  (error.code === 'VALIDATION_ERROR' || error.status === 422)
                ? formatFriendlyApiErrorMessage(
                    error,
                    'Could not resolve the scanned barcode.',
                    error.details
                      .filter(
                        (detail) => !isTechnicalProtocolField(detail.field)
                      )
                      .map((detail) => detail.issue)
                  )
                : formatFriendlyApiErrorMessage(
                    error,
                    'Could not resolve the scanned barcode.'
                  );
        setScanFeedback({
          variant: 'danger',
          message,
          supportRef: getServerSupportTraceId(error),
        });
      }
    });
    scanQueueRef.current = nextRun.finally(() => {
      setQueuedScans((count) => Math.max(0, count - 1));
    });
    return nextRun;
  };

  const handleHardwareScan = (scannedCode: string) => {
    hardwareScanHandledRef.current = true;
    queueMicrotask(() => {
      hardwareScanHandledRef.current = false;
    });
    setManualBarcode('');
    void handleBarcodeResolve(scannedCode);
  };

  const handleManualBarcodeSubmit = () => {
    const trimmed = manualBarcode.trim();
    if (!trimmed || !isScannerEnabled) {
      return;
    }
    setManualBarcode('');
    void handleBarcodeResolve(trimmed);
  };

  const handleManualBarcodeKeyDown = (
    event: KeyboardEvent<HTMLInputElement>
  ) => {
    if (event.key !== 'Enter') {
      return;
    }
    event.preventDefault();
    const candidateCode = event.currentTarget.value.trim();
    queueMicrotask(() => {
      if (!hardwareScanHandledRef.current && candidateCode) {
        setManualBarcode('');
        void handleBarcodeResolve(candidateCode);
      }
    });
  };

  useBarcodeScanner({
    enabled: isScannerEnabled,
    onScan: handleHardwareScan,
    allowInInputRef: barcodeInputRef,
  });

  const retryLookups = () => {
    if (locationsQuery.isError) void locationsQuery.refetch();
    if (loadTargets && reversalsQuery.isError) void reversalsQuery.refetch();
    if (loadTargets) {
      for (const q of targetQueries) {
        if (q.isError) void q.refetch();
      }
    }
  };

  const lookupsErrorFeedback = hasLookupsError
    ? queryErrorFeedback(lookupsError, {
        fallbackTitle: 'Could not load shelf locations',
        fallbackMessage:
          'Unable to load shelf locations or recent stock entries.',
      })
    : null;
  const lookupsErrorMessage = lookupsErrorFeedback?.message;
  const isRetryingLookups =
    locationsQuery.isFetching ||
    (loadTargets &&
      (reversalsQuery.isFetching || targetQueries.some((q) => q.isFetching)));

  const headerProps = {
    transactionType,
    taskMode,
    isOpeningStock,
    countDirection,
    reversesTxnId,
    disabled: isFormDisabled,
    reversibleTransactions,
    control,
    errors,
    onSelectTask: handleSelectTask,
    onToggleOpeningStock: handleToggleOpeningStock,
    onSelectCountDirection: handleSelectCountDirection,
    onExitReversal: handleExitReversal,
    onReasonChoiceChange: handleReasonChoiceChange,
    onReversalTargetChange: handleReversalTargetChange,
  };

  const linesError =
    errors.lines?.root?.message ??
    (typeof errors.lines?.message === 'string'
      ? errors.lines.message
      : undefined);

  const readOnlyNotice =
    runtime === 'BranchLocal' && !canWriteAdjustments
      ? {
          title: 'Read-only access',
          body: 'You need permission to update stock.',
        }
      : null;

  const lineRowBaseProps = {
    branchId,
    totalLines: fields.length,
    transactionType,
    disabled: isFormDisabled,
    productsById,
    locations,
    control,
    onProductChange: handleLineProductChange,
    onSelectLot: handleSelectLot,
    onRemove: handleRemoveLine,
  };

  const showScanBar = canWriteAdjustments && transactionType !== 'REVERSAL';

  const scanBarProps = {
    inputRef: barcodeInputRef,
    code: manualBarcode,
    isResolving: isScanBusy,
    disabled: isFormDisabled || isScanBusy,
    feedback: scanFeedback,
    onCodeChange: setManualBarcode,
    onKeyDown: handleManualBarcodeKeyDown,
    onSubmitCode: handleManualBarcodeSubmit,
    onDismissFeedback: () => setScanFeedback(null),
  };

  return {
    canAccessTab,
    canWriteAdjustments,
    runtime,
    products,
    locations,
    reversibleTransactions,
    reversalsTruncated,
    isLoadingLookups,
    hasLookupsError,
    lookupsErrorMessage,
    lookupsErrorFeedback,
    isRetryingLookups,
    lookupSupportRef: lookupsErrorFeedback?.supportRef,
    linesError,
    readOnlyNotice,
    showScanBar,
    scanBarProps,
    headerProps,
    lineRowBaseProps,
    retryLookups,
    backToAdjustments:
      loadTargets && (hasTargetsError || reversalsQuery.isError)
        ? () => handleTransactionTypeChange('ADJUSTMENT_IN')
        : undefined,
    control,
    errors,
    isDirty,
    fields,
    transactionType,
    reversesTxnId,
    submitError,
    isSubmittingForm,
    isResolvingBarcode: isScanBusy,
    isFormDisabled,
    handleTransactionTypeChange,
    handleReversalTargetChange,
    handleLineProductChange,
    handleAddLine,
    handleRemoveLine,
    resetForm,
    onSubmit,
  };
}
