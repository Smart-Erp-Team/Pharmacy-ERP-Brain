import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  formatTransportErrorMessage,
  getApiErrorTitle,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { CategoryFormValues } from './categorySchema';
import type {
  CreateProductFormValues,
  EditProductFormValues,
} from './productSchema';
import type {
  CreateUomFormValues,
  EditUomFormValues,
  ReorderRuleFormValues,
} from './uomReorderSchema';

const LEGACY_USAGE_CONFLICT_MESSAGE =
  'Cannot modify base UOM or tracking policy for a product that has existing stock balances or posted transaction history.';
const EXPANDED_USAGE_CONFLICT_MESSAGE =
  'Catalog usage prevents this change. Check inventory, sales, non-cancelled purchase orders or vendor returns, and active supplier catalog links.';

function mapCategoryField(field: string): Path<CategoryFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'code':
      return 'code';
    case 'name':
      return 'name';
    case 'description':
      return 'description';
    case 'parent_category_id':
      return 'parent_category_id';
    case 'is_active':
      return 'is_active';
    default:
      return null;
  }
}

type UnitErrorKey = 'main_uom' | 'strip_uom' | 'tablet_uom';

type UnitErrorProp =
  | 'uom_code'
  | 'display_name'
  | 'is_sellable'
  | 'is_purchasable'
  | 'sale_unit_price';

interface CreateUomMapOptions {
  readonly includeStrip?: boolean;
  readonly includeTablet?: boolean;
}

function getBaseUnitKey(options: CreateUomMapOptions): UnitErrorKey {
  if (options.includeTablet) {
    return 'tablet_uom';
  }
  if (options.includeStrip) {
    return 'strip_uom';
  }
  return 'main_uom';
}

function mapIndexedUomField(
  normalizedField: string,
  options: CreateUomMapOptions
): Path<CreateProductFormValues> | null {
  const match =
    /^(?:uoms(?:\[(\d+)\]|\.(\d+))|(main_uom|strip_uom|tablet_uom))\.(.+)$/.exec(
      normalizedField
    );
  if (!match) {
    return null;
  }

  const indexRaw = match[1] ?? match[2];
  const explicitPrefix = match[3];
  const prop = match[4] ?? '';
  const hasStrip = Boolean(options.includeStrip);
  const hasTablet = Boolean(options.includeTablet);

  let targetPrefix: UnitErrorKey | null = null;
  if (
    explicitPrefix === 'main_uom' ||
    explicitPrefix === 'strip_uom' ||
    explicitPrefix === 'tablet_uom'
  ) {
    targetPrefix = explicitPrefix;
  } else if (indexRaw === '0') {
    targetPrefix = getBaseUnitKey(options);
  } else if (indexRaw === '1') {
    if (hasTablet && hasStrip) {
      targetPrefix = 'strip_uom';
    } else if (hasTablet || hasStrip) {
      targetPrefix = 'main_uom';
    }
  } else if (indexRaw === '2' && hasTablet && hasStrip) {
    targetPrefix = 'main_uom';
  }

  if (!targetPrefix) {
    return null;
  }

  if (prop === 'conversion_to_base') {
    if (targetPrefix === 'main_uom' && hasStrip) {
      return 'strips_per_main';
    }
    if (
      (targetPrefix === 'strip_uom' && hasTablet) ||
      (targetPrefix === 'main_uom' && !hasStrip && hasTablet)
    ) {
      return 'tablets_per_parent';
    }
    return null;
  }

  // Only map fields that have a rendered error slot in the current form layout;
  // unrendered fields return null so they surface in the top-level banner instead of being swallowed.
  if (prop === 'display_name' && !hasStrip && !hasTablet) {
    return null;
  }
  if (prop === 'is_purchasable' && targetPrefix !== 'main_uom') {
    return null;
  }
  if (targetPrefix === 'strip_uom' && !hasStrip) {
    return null;
  }
  if (targetPrefix === 'tablet_uom' && !hasTablet) {
    return null;
  }

  const unitProp: UnitErrorProp | null =
    prop === 'uom_code' ||
    prop === 'display_name' ||
    prop === 'is_sellable' ||
    prop === 'is_purchasable' ||
    prop === 'sale_unit_price'
      ? prop
      : null;

  return unitProp ? `${targetPrefix}.${unitProp}` : null;
}

function mapCreateProductField(
  field: string,
  options: CreateUomMapOptions = {}
): Path<CreateProductFormValues> | null {
  const normalized = normalizeWireFieldPath(field);
  switch (normalized) {
    case 'category_id':
      return 'category_id';
    case 'sku':
      return 'sku';
    case 'name':
      return 'name';
    case 'barcode':
      return 'barcode';
    case 'generic_name':
      return 'generic_name';
    case 'brand_name':
      return 'brand_name';
    case 'lot_tracking_required':
      return 'lot_tracking_required';
    case 'expiry_alert_days':
      return 'expiry_alert_days';
    case 'tax_rate':
    case 'tax_percent':
      return 'tax_percent';
    case 'base_uom_code':
      return `${getBaseUnitKey(options)}.uom_code`;
    default:
      return mapIndexedUomField(normalized, options);
  }
}

function mapEditProductField(
  field: string
): Path<EditProductFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'category_id':
      return 'category_id';
    case 'sku':
      return 'sku';
    case 'base_uom_code':
      return 'base_uom_code';
    case 'name':
      return 'name';
    case 'barcode':
      return 'barcode';
    case 'generic_name':
      return 'generic_name';
    case 'brand_name':
      return 'brand_name';
    case 'lot_tracking_required':
      return 'lot_tracking_required';
    case 'expiry_alert_days':
      return 'expiry_alert_days';
    case 'is_active':
      return 'is_active';
    case 'tax_rate':
    case 'tax_percent':
      return 'tax_percent';
    default:
      return null;
  }
}

function mapCreateUomField(field: string): Path<CreateUomFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'uom_code':
      return 'uom_code';
    case 'display_name':
      return 'display_name';
    case 'conversion_to_base':
      return 'conversion_to_base';
    case 'is_base':
      return 'is_base';
    case 'is_sellable':
      return 'is_sellable';
    case 'is_purchasable':
      return 'is_purchasable';
    case 'sale_unit_price':
      return 'sale_unit_price';
    default:
      return null;
  }
}

function mapEditUomField(field: string): Path<EditUomFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'display_name':
      return 'display_name';
    case 'conversion_to_base':
      return 'conversion_to_base';
    case 'is_sellable':
      return 'is_sellable';
    case 'is_purchasable':
      return 'is_purchasable';
    case 'sale_unit_price':
      return 'sale_unit_price';
    case 'is_active':
      return 'is_active';
    default:
      return null;
  }
}

function mapReorderRuleField(
  field: string
): Path<ReorderRuleFormValues> | null {
  switch (normalizeWireFieldPath(field)) {
    case 'reorder_point_base':
      return 'reorder_point_base';
    case 'reorder_quantity_base':
      return 'reorder_quantity_base';
    case 'max_quantity_base':
      return 'max_quantity_base';
    case 'is_active':
      return 'is_active';
    default:
      return null;
  }
}

function requiresTopLevelBanner(error: ApiClientError): boolean {
  return (
    (error.status !== undefined && error.status >= 500) ||
    error.status === 400 ||
    error.status === 403 ||
    error.status === 404 ||
    error.status === 409 ||
    error.code === 'MALFORMED_REQUEST' ||
    error.code === 'FORBIDDEN' ||
    error.code === 'FORBIDDEN_BRANCH' ||
    error.code === 'NOT_FOUND' ||
    error.code === 'CONFLICT' ||
    error.code === 'IDEMPOTENCY_MISMATCH' ||
    error.code === 'INVALID_STATE_TRANSITION'
  );
}

export function formatCatalogMutationError(
  error: unknown,
  fallbackMessage: string
): string {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallbackMessage);
  }

  if (getRuntimeModeMismatchKind(error) === 'cloud-only') {
    return 'Catalog changes can only be made in Central Office (Cloud). Switch to Central Office and try again.';
  }

  if (
    error.status === 409 &&
    error.code === 'CONFLICT' &&
    !error.details.length &&
    error.message === LEGACY_USAGE_CONFLICT_MESSAGE
  ) {
    return EXPANDED_USAGE_CONFLICT_MESSAGE;
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have access to the selected branch.',
      nonProtocolIssues
    );
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have permission to make this catalog change.',
      nonProtocolIssues
    );
  }

  if (error.code === 'VALIDATION_ERROR' || error.status === 422) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      nonProtocolIssues
    );
  }

  return formatFriendlyApiErrorMessage(error, fallbackMessage);
}

export function catalogFormErrorFeedback(
  error: unknown,
  message: string | null,
  fallbackTitle: string
): ErrorFeedback | null {
  if (!message) {
    return null;
  }
  return {
    title: getApiErrorTitle(error, fallbackTitle),
    message,
    supportRef: getServerSupportTraceId(error),
  };
}

function applyMappedApiError<TFieldValues extends FieldValues>(
  error: unknown,
  fallbackMessage: string,
  setError: UseFormSetError<TFieldValues>,
  mapField: (field: string) => Path<TFieldValues> | null,
  mapDuplicateConflictField?: (message: string) => Path<TFieldValues> | null
): string | null {
  if (!(error instanceof ApiClientError)) {
    return formatTransportErrorMessage(error, fallbackMessage);
  }

  if (getRuntimeModeMismatchKind(error) === 'cloud-only') {
    return 'Catalog changes can only be made in Central Office (Cloud). Switch to Central Office and try again.';
  }

  if (
    error.status === 409 &&
    error.code === 'CONFLICT' &&
    !error.details.length &&
    error.message === LEGACY_USAGE_CONFLICT_MESSAGE
  ) {
    return EXPANDED_USAGE_CONFLICT_MESSAGE;
  }

  if (error.code === 'IDEMPOTENCY_MISMATCH') {
    return formatFriendlyApiErrorMessage(error, fallbackMessage);
  }

  if (error.code === 'FORBIDDEN_BRANCH') {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have access to the selected branch.',
      nonProtocolIssues
    );
  }

  if (error.code === 'FORBIDDEN' || error.status === 403) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      'You do not have permission to make this catalog change.',
      nonProtocolIssues
    );
  }

  if (error.code === 'MALFORMED_REQUEST' || error.status === 400) {
    const nonProtocolIssues = error.details
      .filter((detail) => !isTechnicalProtocolField(detail.field))
      .map((detail) => detail.issue);
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      nonProtocolIssues
    );
  }

  let mappedFieldError = false;
  const unmappedIssues: string[] = [];

  for (const detail of error.details) {
    if (isTechnicalProtocolField(detail.field)) {
      continue;
    }
    if (!detail.field) {
      unmappedIssues.push(detail.issue);
      continue;
    }
    const targetPath = mapField(detail.field);
    if (targetPath) {
      setError(targetPath, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mappedFieldError = true;
    } else {
      unmappedIssues.push(detail.issue);
    }
  }

  if (
    error.status === 409 &&
    error.code === 'CONFLICT' &&
    !mappedFieldError &&
    mapDuplicateConflictField
  ) {
    const conflictField = mapDuplicateConflictField(error.message);
    if (conflictField) {
      setError(conflictField, {
        type: 'server',
        message: formatApiErrorText(error.message),
      });
    }
  }

  if (
    !mappedFieldError ||
    unmappedIssues.length > 0 ||
    requiresTopLevelBanner(error)
  ) {
    return formatFriendlyApiErrorMessage(
      error,
      fallbackMessage,
      unmappedIssues
    );
  }

  return null;
}

export function applyCategoryFormApiError(
  error: unknown,
  setError: UseFormSetError<CategoryFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to save category. Please try again.',
    setError,
    mapCategoryField,
    (message) =>
      /category.*code.*already exists/i.test(message) ? 'code' : null
  );
}

export function applyCreateProductFormApiError(
  error: unknown,
  setError: UseFormSetError<CreateProductFormValues>,
  options?: CreateUomMapOptions
): string | null {
  return applyMappedApiError(
    error,
    'Unable to add medicine. Please try again.',
    setError,
    (field) => mapCreateProductField(field, options),
    (message) => {
      if (/sku.*already exists/i.test(message)) return 'sku';
      if (/barcode.*already exists/i.test(message)) return 'barcode';
      return null;
    }
  );
}

export function applyEditProductFormApiError(
  error: unknown,
  setError: UseFormSetError<EditProductFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to update product. Please try again.',
    setError,
    mapEditProductField,
    (message) => {
      if (/sku.*already exists/i.test(message)) return 'sku';
      if (/barcode.*already exists/i.test(message)) return 'barcode';
      return null;
    }
  );
}

export function applyCreateUomFormApiError(
  error: unknown,
  setError: UseFormSetError<CreateUomFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to add unit of measure. Please try again.',
    setError,
    mapCreateUomField,
    (message) =>
      /(?:unit of measure|uom).*code.*already exists/i.test(message)
        ? 'uom_code'
        : null
  );
}

export function applyEditUomFormApiError(
  error: unknown,
  setError: UseFormSetError<EditUomFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to update unit of measure. Please try again.',
    setError,
    mapEditUomField
  );
}

export function applyReorderRuleFormApiError(
  error: unknown,
  setError: UseFormSetError<ReorderRuleFormValues>
): string | null {
  return applyMappedApiError(
    error,
    'Unable to save reorder rule. Please try again.',
    setError,
    mapReorderRuleField
  );
}
