import { formatCurrencyAmount } from '../../../lib/formatCurrencyAmount';
import { z } from 'zod';
import type {
  CreateProductRequest,
  CreateProductUomItemRequest,
  Product,
  UpdateProductRequest,
} from '../../../types/api';
import {
  CONVERSION_FACTOR_MAX_INT,
  countDecimalPlaces,
  exceedsMaxIntegerDigits,
  MONEY_OR_QTY_MAX_DECIMALS,
  MONEY_OR_QTY_MAX_INT_DIGITS,
  MONEY_OR_QTY_MAX_LABEL,
  parseNonNegativeDecimal,
  parseSignedDecimal,
  TAX_PERCENT_MAX_DECIMALS,
} from './catalogDecimalUtils';

function isValidHttpUrl(value: string): boolean {
  try {
    const parsed = new URL(value);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

function normalizeOptionalString(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function parsePositiveIntegerFactor(value: string): number | null {
  const trimmed = value.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isSafeInteger(parsed) &&
    parsed > 1 &&
    parsed <= CONVERSION_FACTOR_MAX_INT
    ? parsed
    : null;
}

function validateSellablePrice(
  isSellable: boolean,
  rawPrice: string,
  ctx: z.RefinementCtx,
  path: (string | number)[]
): void {
  if (!isSellable) {
    return;
  }
  const trimmed = rawPrice.trim();
  if (!trimmed) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: 'Sale unit price is required when UOM is sellable',
    });
    return;
  }
  const parsed = parseSignedDecimal(trimmed);
  if (trimmed.startsWith('-') || parsed === null || parsed < 0) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: 'Sale unit price must be a non-negative number',
    });
    return;
  }
  if (countDecimalPlaces(trimmed) > MONEY_OR_QTY_MAX_DECIMALS) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: `Sale unit price supports at most ${MONEY_OR_QTY_MAX_DECIMALS} decimal places`,
    });
    return;
  }
  if (exceedsMaxIntegerDigits(trimmed, MONEY_OR_QTY_MAX_INT_DIGITS)) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: `Sale unit price must not exceed ${MONEY_OR_QTY_MAX_LABEL}`,
    });
  }
}

/**
 * Converts a Stage 1 fractional `tax_rate` number (`0..1`, e.g. `0.14`) into a
 * clean display percent string (e.g. `"14"` or `"14.5"`) without IEEE-754 float drift.
 */
export function taxRateDtoToPercentString(taxRate: number): string {
  if (!Number.isFinite(taxRate) || taxRate <= 0) {
    return '0';
  }
  const cleanPercent = Number((taxRate * 100).toPrecision(12));
  return String(cleanPercent);
}

/**
 * Converts a display percent string (`"14"` -> `0.14`) into a native Stage 1
 * fractional `tax_rate` number (`0..1`) without IEEE-754 float drift.
 */
export function percentToTaxRateDto(percent: string): number {
  const parsed = parseNonNegativeDecimal(percent);
  if (parsed === null || parsed <= 0) {
    return 0;
  }
  return Number((parsed / 100).toPrecision(12));
}

const optionalImageUrlSchema = z
  .string()
  .trim()
  .max(300, 'Image URL must be at most 300 characters')
  .refine(
    (value) => value === '' || isValidHttpUrl(value),
    'Image URL must be a valid http or https URL'
  );

const taxPercentSchema = z
  .string()
  .trim()
  .min(1, 'Tax rate is required')
  .superRefine((value, ctx) => {
    const parsed = parseSignedDecimal(value);
    if (parsed === null) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'Tax rate must be a valid number',
      });
      return;
    }
    if (value.startsWith('-') || parsed < 0 || parsed > 100) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'Tax rate must be between 0 and 100',
      });
      return;
    }
    if (countDecimalPlaces(value) > TAX_PERCENT_MAX_DECIMALS) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: `Tax rate supports at most ${TAX_PERCENT_MAX_DECIMALS} decimal places`,
      });
    }
  });

const expiryAlertDaysSchema = z
  .string()
  .trim()
  .min(1, 'Expiry alert days is required')
  .superRefine((value, ctx) => {
    if (!/^-?\d+$/.test(value)) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'Expiry alert days must be a whole number between 0 and 3650',
      });
      return;
    }
    const parsed = Number(value);
    if (
      value.startsWith('-') ||
      !Number.isInteger(parsed) ||
      parsed < 0 ||
      parsed > 3650
    ) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        message: 'Expiry alert days must be between 0 and 3650',
      });
    }
  });

const baseUomFormSchema = z
  .object({
    uom_code: z
      .string()
      .trim()
      .min(1, 'Base UOM code is required')
      .max(20, 'Base UOM code must be at most 20 characters'),
    display_name: z
      .string()
      .trim()
      .min(1, 'Display name is required')
      .max(50, 'Display name must be at most 50 characters'),
    is_sellable: z.boolean(),
    is_purchasable: z.boolean(),
    sale_unit_price: z.string().trim(),
  })
  .superRefine((values, ctx) => {
    validateSellablePrice(values.is_sellable, values.sale_unit_price, ctx, [
      'sale_unit_price',
    ]);
  });

const subUnitUomFormSchema = z.object({
  uom_code: z.string().trim(),
  display_name: z.string().trim(),
  conversion_to_base: z.string().trim(),
  is_sellable: z.boolean(),
  is_purchasable: z.boolean(),
  sale_unit_price: z.string().trim(),
});

type SubUnitUomFormValues = z.infer<typeof subUnitUomFormSchema>;

function validateActiveSubUnit(
  uom: SubUnitUomFormValues,
  fieldKey: 'strip_uom' | 'box_uom',
  label: 'Strip' | 'Box',
  ctx: z.RefinementCtx
): number | null {
  const code = uom.uom_code.trim();
  if (!code) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'uom_code'],
      message: `${label} UOM code is required`,
    });
  } else if (code.length > 20) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'uom_code'],
      message: `${label} UOM code must be at most 20 characters`,
    });
  }

  const displayName = uom.display_name.trim();
  if (!displayName) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'display_name'],
      message: 'Display name is required',
    });
  } else if (displayName.length > 50) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'display_name'],
      message: 'Display name must be at most 50 characters',
    });
  }

  let parsedConversion: number | null = null;
  const rawConversion = uom.conversion_to_base.trim();
  if (!rawConversion) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'conversion_to_base'],
      message: `Base units per ${label.toLowerCase()} is required`,
    });
  } else {
    parsedConversion = parsePositiveIntegerFactor(rawConversion);
    if (parsedConversion === null) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: [fieldKey, 'conversion_to_base'],
        message: 'Conversion factor must be a whole number greater than 1',
      });
    }
  }

  validateSellablePrice(uom.is_sellable, uom.sale_unit_price, ctx, [
    fieldKey,
    'sale_unit_price',
  ]);

  return parsedConversion;
}

const productCoreFields = {
  category_id: z.string().trim().min(1, 'Category is required'),
  sku: z
    .string()
    .trim()
    .min(1, 'SKU is required')
    .max(40, 'SKU must be at most 40 characters'),
  name: z
    .string()
    .trim()
    .min(1, 'Product name is required')
    .max(180, 'Product name must be at most 180 characters'),
  barcode: z.string().trim().max(80, 'Barcode must be at most 80 characters'),
  generic_name: z
    .string()
    .trim()
    .max(180, 'Generic name must be at most 180 characters'),
  brand_name: z
    .string()
    .trim()
    .max(180, 'Brand name must be at most 180 characters'),
  image_url: optionalImageUrlSchema,
  tax_percent: taxPercentSchema,
  lot_tracking_required: z.boolean(),
  expiry_alert_days: expiryAlertDaysSchema,
};

export const createProductFormSchema = z
  .object({
    ...productCoreFields,
    sold_in_sub_units: z.boolean(),
    base_uom: baseUomFormSchema,
    include_strip: z.boolean(),
    strip_uom: subUnitUomFormSchema,
    box_uom: subUnitUomFormSchema,
  })
  .superRefine((values, ctx) => {
    if (!values.sold_in_sub_units) {
      return;
    }

    const stripConversion = values.include_strip
      ? validateActiveSubUnit(values.strip_uom, 'strip_uom', 'Strip', ctx)
      : null;
    const boxConversion = validateActiveSubUnit(
      values.box_uom,
      'box_uom',
      'Box',
      ctx
    );

    if (
      values.include_strip &&
      stripConversion !== null &&
      boxConversion !== null &&
      boxConversion <= stripConversion
    ) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['box_uom', 'conversion_to_base'],
        message:
          'Total base units per box must be greater than base units per strip',
      });
    }

    const seenCodes = new Set<string>();
    const baseCode = values.base_uom.uom_code.trim().toLowerCase();
    if (baseCode) {
      seenCodes.add(baseCode);
    }

    const activeSubUnits: Array<{
      fieldKey: 'strip_uom' | 'box_uom';
      code: string;
    }> = [];
    if (values.include_strip) {
      activeSubUnits.push({
        fieldKey: 'strip_uom',
        code: values.strip_uom.uom_code.trim(),
      });
    }
    activeSubUnits.push({
      fieldKey: 'box_uom',
      code: values.box_uom.uom_code.trim(),
    });

    for (const unit of activeSubUnits) {
      if (!unit.code) {
        continue;
      }
      const normalized = unit.code.toLowerCase();
      if (seenCodes.has(normalized)) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: [unit.fieldKey, 'uom_code'],
          message: 'UOM codes must be unique across all product units',
        });
      } else {
        seenCodes.add(normalized);
      }
    }
  });

export type CreateProductFormValues = z.infer<typeof createProductFormSchema>;

export const DEFAULT_CREATE_PRODUCT_FORM_VALUES: CreateProductFormValues = {
  category_id: '',
  sku: '',
  name: '',
  barcode: '',
  generic_name: '',
  brand_name: '',
  image_url: '',
  tax_percent: '0',
  lot_tracking_required: false,
  expiry_alert_days: '0',
  sold_in_sub_units: false,
  base_uom: {
    uom_code: 'BOX',
    display_name: 'Box',
    is_sellable: true,
    is_purchasable: true,
    sale_unit_price: '',
  },
  include_strip: false,
  strip_uom: {
    uom_code: 'STRIP',
    display_name: 'Strip',
    conversion_to_base: '',
    is_sellable: true,
    is_purchasable: false,
    sale_unit_price: '',
  },
  box_uom: {
    uom_code: 'BOX',
    display_name: 'Box',
    conversion_to_base: '',
    is_sellable: true,
    is_purchasable: true,
    sale_unit_price: '',
  },
};

export const DEFAULT_CREATE_PRODUCT_VALUES = DEFAULT_CREATE_PRODUCT_FORM_VALUES;

function toSubUnitUomPayload(
  uom: SubUnitUomFormValues
): CreateProductUomItemRequest {
  return {
    uom_code: uom.uom_code.trim(),
    display_name: uom.display_name.trim(),
    conversion_to_base: Number(uom.conversion_to_base.trim()),
    sale_unit_price: uom.is_sellable
      ? (parseNonNegativeDecimal(uom.sale_unit_price) ?? 0)
      : null,
    is_base: false,
    is_sellable: uom.is_sellable,
    is_purchasable: uom.is_purchasable,
  };
}

export function toCreateProductPayload(
  values: CreateProductFormValues
): CreateProductRequest {
  const baseUomCode = values.base_uom.uom_code.trim();
  const baseUom: CreateProductUomItemRequest = {
    uom_code: baseUomCode,
    display_name: values.base_uom.display_name.trim(),
    conversion_to_base: 1,
    sale_unit_price: values.base_uom.is_sellable
      ? (parseNonNegativeDecimal(values.base_uom.sale_unit_price) ?? 0)
      : null,
    is_base: true,
    is_sellable: values.base_uom.is_sellable,
    is_purchasable: values.base_uom.is_purchasable,
  };

  const uoms: CreateProductUomItemRequest[] = values.sold_in_sub_units
    ? [
        baseUom,
        ...(values.include_strip
          ? [toSubUnitUomPayload(values.strip_uom)]
          : []),
        toSubUnitUomPayload(values.box_uom),
      ]
    : [baseUom];

  return {
    category_id: values.category_id.trim(),
    sku: values.sku.trim(),
    barcode: normalizeOptionalString(values.barcode),
    name: values.name.trim(),
    generic_name: normalizeOptionalString(values.generic_name),
    brand_name: normalizeOptionalString(values.brand_name),
    base_uom_code: baseUomCode,
    tax_rate: percentToTaxRateDto(values.tax_percent),
    image_url: normalizeOptionalString(values.image_url),
    lot_tracking_required: values.lot_tracking_required,
    expiry_alert_days: Number(values.expiry_alert_days.trim()),
    uoms,
  };
}

export const editProductFormSchema = z.object({
  ...productCoreFields,
  base_uom_code: z
    .string()
    .trim()
    .min(1, 'Base UOM code is required')
    .max(20, 'Base UOM code must be at most 20 characters'),
  is_active: z.boolean(),
});

export type EditProductFormValues = z.infer<typeof editProductFormSchema>;

export function productDtoToEditFormValues(
  product: Product
): EditProductFormValues {
  return {
    category_id: product.category_id,
    sku: product.sku,
    base_uom_code: product.base_uom_code,
    name: product.name,
    barcode: product.barcode ?? '',
    generic_name: product.generic_name ?? '',
    brand_name: product.brand_name ?? '',
    image_url: product.image_url ?? '',
    tax_percent: taxRateDtoToPercentString(product.tax_rate),
    lot_tracking_required: product.lot_tracking_required,
    expiry_alert_days: String(product.expiry_alert_days),
    is_active: product.is_active,
  };
}

export function toPatchProductPayload(
  values: EditProductFormValues,
  existingProduct?: Product
): UpdateProductRequest {
  const full: UpdateProductRequest = {
    category_id: values.category_id.trim(),
    sku: values.sku.trim(),
    base_uom_code: values.base_uom_code.trim(),
    barcode: normalizeOptionalString(values.barcode),
    name: values.name.trim(),
    generic_name: normalizeOptionalString(values.generic_name),
    brand_name: normalizeOptionalString(values.brand_name),
    tax_rate: percentToTaxRateDto(values.tax_percent),
    image_url: normalizeOptionalString(values.image_url),
    lot_tracking_required: values.lot_tracking_required,
    expiry_alert_days: Number(values.expiry_alert_days.trim()),
    is_active: values.is_active,
  };

  if (!existingProduct) {
    return full;
  }

  const diff: UpdateProductRequest = {};
  if (full.category_id !== existingProduct.category_id) {
    diff.category_id = full.category_id;
  }
  if (full.sku !== existingProduct.sku) {
    diff.sku = full.sku;
  }
  if (full.base_uom_code !== existingProduct.base_uom_code) {
    diff.base_uom_code = full.base_uom_code;
  }
  if (full.barcode !== (existingProduct.barcode ?? null)) {
    diff.barcode = full.barcode;
  }
  if (full.name !== existingProduct.name) {
    diff.name = full.name;
  }
  if (full.generic_name !== (existingProduct.generic_name ?? null)) {
    diff.generic_name = full.generic_name;
  }
  if (full.brand_name !== (existingProduct.brand_name ?? null)) {
    diff.brand_name = full.brand_name;
  }
  if (full.tax_rate !== existingProduct.tax_rate) {
    diff.tax_rate = full.tax_rate;
  }
  if (full.image_url !== (existingProduct.image_url ?? null)) {
    diff.image_url = full.image_url;
  }
  if (full.lot_tracking_required !== existingProduct.lot_tracking_required) {
    diff.lot_tracking_required = full.lot_tracking_required;
  }
  if (full.expiry_alert_days !== existingProduct.expiry_alert_days) {
    diff.expiry_alert_days = full.expiry_alert_days;
  }
  if (full.is_active !== existingProduct.is_active) {
    diff.is_active = full.is_active;
  }
  return diff;
}

export const toProductPatchPayload = toPatchProductPayload;
export const toUpdateProductPayload = toPatchProductPayload;

// The API accepts Guid values regardless of version. Empty means invalid, null means list.
export function readProductLink(params: URLSearchParams): string | null {
  const ids = params.getAll('productId');
  if (!ids.length) return null;
  const id = ids[0].toLowerCase();
  return ids.length === 1 &&
    /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/.test(id) &&
    id !== '00000000-0000-0000-0000-000000000000'
    ? id
    : '';
}
export function formatProductUnitPrice(
  price: number | null | undefined
): string | null {
  return typeof price === 'number' && Number.isFinite(price)
    ? formatCurrencyAmount(price, 'EGP', 'unit')
    : null;
}
