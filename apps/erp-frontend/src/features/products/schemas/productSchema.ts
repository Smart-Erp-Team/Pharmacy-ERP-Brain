import { formatCurrencyAmount } from '../../../lib/formatCurrencyAmount';
import { normalizeCatalogBarcodeInput } from '../../../lib/barcode/gs1Parser';
import { z } from 'zod';
import type {
  CreateProductRequest,
  CreateProductUomItemRequest,
  Product,
  UpdateProductRequest,
} from '../../../types/api';
import {
  CONVERSION_FACTOR_MAX_INT,
  CONVERSION_FACTOR_MAX_LABEL,
  countDecimalPlaces,
  exceedsMaxIntegerDigits,
  MONEY_OR_QTY_MAX_DECIMALS,
  MONEY_OR_QTY_MAX_INT_DIGITS,
  MONEY_OR_QTY_MAX_LABEL,
  parseNonNegativeDecimal,
  parseSignedDecimal,
  TAX_PERCENT_MAX_DECIMALS,
} from './catalogDecimalUtils';
import {
  computeTopDownUnitFactors,
  parseWholeCountAtLeastTwo,
} from './productUnitMath';

function normalizeOptionalString(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function validateSellablePrice(
  isSellable: boolean,
  rawPrice: string,
  ctx: z.RefinementCtx,
  path: (string | number)[],
  label = 'Selling price'
): void {
  if (!isSellable) {
    return;
  }
  const trimmed = rawPrice.trim();
  if (!trimmed) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: `${label} is required when sold at POS`,
    });
    return;
  }
  const parsed = parseSignedDecimal(trimmed);
  if (trimmed.startsWith('-') || parsed === null || parsed < 0) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: 'Selling price must be 0 or higher',
    });
    return;
  }
  if (countDecimalPlaces(trimmed) > MONEY_OR_QTY_MAX_DECIMALS) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: `${label} supports at most ${MONEY_OR_QTY_MAX_DECIMALS} decimal places`,
    });
    return;
  }
  if (exceedsMaxIntegerDigits(trimmed, MONEY_OR_QTY_MAX_INT_DIGITS)) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path,
      message: `${label} must not exceed ${MONEY_OR_QTY_MAX_LABEL}`,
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

const mainUomFormSchema = z
  .object({
    uom_code: z
      .string()
      .trim()
      .min(1, 'Main unit code is required')
      .max(20, 'Unit code must be at most 20 characters'),
    display_name: z
      .string()
      .trim()
      .min(1, 'Main unit name is required')
      .max(50, 'Unit name must be at most 50 characters'),
    is_sellable: z.boolean(),
    is_purchasable: z.boolean(),
    sale_unit_price: z.string().trim(),
  })
  .superRefine((values, ctx) => {
    validateSellablePrice(values.is_sellable, values.sale_unit_price, ctx, [
      'sale_unit_price',
    ]);
  });

const subUnitEntrySchema = z.object({
  uom_code: z.string().trim(),
  display_name: z.string().trim(),
  is_sellable: z.boolean(),
  is_purchasable: z.boolean(),
  sale_unit_price: z.string().trim(),
});

type SubUnitEntryValues = z.infer<typeof subUnitEntrySchema>;

function validateActiveSubUnitEntry(
  uom: SubUnitEntryValues,
  fieldKey: 'strip_uom' | 'tablet_uom',
  label: 'Strip' | 'Tablet',
  ctx: z.RefinementCtx
): void {
  const code = uom.uom_code.trim();
  if (!code) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'uom_code'],
      message: `${label} unit code is required`,
    });
  } else if (code.length > 20) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'uom_code'],
      message: `${label} unit code must be at most 20 characters`,
    });
  }

  const displayName = uom.display_name.trim();
  if (!displayName) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'display_name'],
      message: `${label} unit name is required`,
    });
  } else if (displayName.length > 50) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      path: [fieldKey, 'display_name'],
      message: `${label} unit name must be at most 50 characters`,
    });
  }

  validateSellablePrice(
    uom.is_sellable,
    uom.sale_unit_price,
    ctx,
    [fieldKey, 'sale_unit_price'],
    `${label} price`
  );
}

const productCoreFields = {
  category_id: z.string().trim().min(1, 'Category is required'),
  sku: z
    .string()
    .trim()
    .min(1, 'Item code (SKU) is required')
    .max(40, 'Item code (SKU) must be at most 40 characters'),
  name: z
    .string()
    .trim()
    .min(1, 'Medicine name is required')
    .max(180, 'Medicine name must be at most 180 characters'),
  barcode: z
    .string()
    .trim()
    .refine(
      (value) => normalizeCatalogBarcodeInput(value).length <= 80,
      'Barcode must be at most 80 characters'
    ),
  generic_name: z
    .string()
    .trim()
    .max(180, 'Generic name must be at most 180 characters'),
  brand_name: z
    .string()
    .trim()
    .max(180, 'Brand name must be at most 180 characters'),
  tax_percent: taxPercentSchema,
  lot_tracking_required: z.boolean(),
  expiry_alert_days: expiryAlertDaysSchema,
};

export const createProductFormSchema = z
  .object({
    ...productCoreFields,
    main_uom: mainUomFormSchema,
    has_strip: z.boolean(),
    strips_per_main: z.string().trim(),
    strip_uom: subUnitEntrySchema,
    has_tablet: z.boolean(),
    tablets_per_parent: z.string().trim(),
    tablet_uom: subUnitEntrySchema,
  })
  .superRefine((values, ctx) => {
    const mainName = values.main_uom.display_name.trim() || 'Box';
    if (values.has_strip) {
      validateActiveSubUnitEntry(values.strip_uom, 'strip_uom', 'Strip', ctx);
      if (!values.strips_per_main.trim()) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['strips_per_main'],
          message: `Strips in 1 ${mainName} is required`,
        });
      } else if (parseWholeCountAtLeastTwo(values.strips_per_main) === null) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['strips_per_main'],
          message: 'Must be a whole number of 2 or more',
        });
      }
    }

    if (values.has_tablet) {
      validateActiveSubUnitEntry(
        values.tablet_uom,
        'tablet_uom',
        'Tablet',
        ctx
      );
      const parentName = values.has_strip
        ? values.strip_uom.display_name.trim() || 'Strip'
        : mainName;
      if (!values.tablets_per_parent.trim()) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['tablets_per_parent'],
          message: `Tablets in 1 ${parentName} is required`,
        });
      } else if (
        parseWholeCountAtLeastTwo(values.tablets_per_parent) === null
      ) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['tablets_per_parent'],
          message: 'Must be a whole number of 2 or more',
        });
      }
    }

    if (values.has_strip && values.has_tablet) {
      const factors = computeTopDownUnitFactors({
        hasStrip: values.has_strip,
        stripsPerMain: values.strips_per_main,
        hasTablet: values.has_tablet,
        tabletsPerParent: values.tablets_per_parent,
      });
      if (factors.overflows) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['tablets_per_parent'],
          message: `Total units per ${mainName} must not exceed ${CONVERSION_FACTOR_MAX_INT.toLocaleString()} (max ${CONVERSION_FACTOR_MAX_LABEL})`,
        });
      }
    }

    if (!values.has_strip && !values.has_tablet) {
      return;
    }

    const seenCodes = new Set<string>();
    const mainCode = values.main_uom.uom_code.trim().toLowerCase();
    if (mainCode) {
      seenCodes.add(mainCode);
    }

    const activeSubUnits: Array<{
      fieldKey: 'strip_uom' | 'tablet_uom';
      code: string;
    }> = [];
    if (values.has_strip) {
      activeSubUnits.push({
        fieldKey: 'strip_uom',
        code: values.strip_uom.uom_code.trim(),
      });
    }
    if (values.has_tablet) {
      activeSubUnits.push({
        fieldKey: 'tablet_uom',
        code: values.tablet_uom.uom_code.trim(),
      });
    }

    for (const unit of activeSubUnits) {
      if (!unit.code) {
        continue;
      }
      const normalized = unit.code.toLowerCase();
      if (seenCodes.has(normalized)) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: [unit.fieldKey, 'uom_code'],
          message: 'Unit codes must be unique across all units',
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
  tax_percent: '0',
  lot_tracking_required: true,
  expiry_alert_days: '30',
  main_uom: {
    uom_code: 'BOX',
    display_name: 'Box',
    is_sellable: true,
    is_purchasable: true,
    sale_unit_price: '',
  },
  has_strip: false,
  strips_per_main: '',
  strip_uom: {
    uom_code: 'STRIP',
    display_name: 'Strip',
    is_sellable: true,
    is_purchasable: false,
    sale_unit_price: '',
  },
  has_tablet: false,
  tablets_per_parent: '',
  tablet_uom: {
    uom_code: 'TAB',
    display_name: 'Tablet',
    is_sellable: true,
    is_purchasable: false,
    sale_unit_price: '',
  },
};

export const DEFAULT_CREATE_PRODUCT_VALUES = DEFAULT_CREATE_PRODUCT_FORM_VALUES;

function requireSellablePriceNumber(rawPrice: string, label: string): number {
  const parsed = parseNonNegativeDecimal(rawPrice);
  if (parsed === null) {
    throw new Error(`${label} must be a valid non-negative price.`);
  }
  return parsed;
}

function buildCreateUomItem(
  uom: {
    uom_code: string;
    display_name: string;
    is_sellable: boolean;
    is_purchasable: boolean;
    sale_unit_price: string;
  },
  conversionToBase: number,
  isBase: boolean,
  label: string
): CreateProductUomItemRequest {
  return {
    uom_code: uom.uom_code.trim(),
    display_name: uom.display_name.trim(),
    conversion_to_base: conversionToBase,
    sale_unit_price: uom.is_sellable
      ? requireSellablePriceNumber(uom.sale_unit_price, label)
      : null,
    is_base: isBase,
    is_sellable: uom.is_sellable,
    is_purchasable: uom.is_purchasable,
  };
}

export function toCreateProductPayload(
  values: CreateProductFormValues
): CreateProductRequest {
  const factors = computeTopDownUnitFactors({
    hasStrip: values.has_strip,
    stripsPerMain: values.strips_per_main,
    hasTablet: values.has_tablet,
    tabletsPerParent: values.tablets_per_parent,
  });
  let baseUomCode: string;
  let uoms: CreateProductUomItemRequest[];

  if (factors.caseKind === 'A') {
    baseUomCode = values.main_uom.uom_code.trim();
    uoms = [buildCreateUomItem(values.main_uom, 1, true, 'Selling price')];
  } else if (factors.caseKind === 'B') {
    if (factors.mainFactor === null) {
      throw new Error('Strips per main unit must be a whole number >= 2.');
    }
    baseUomCode = values.strip_uom.uom_code.trim();
    uoms = [
      buildCreateUomItem(values.strip_uom, 1, true, 'Strip price'),
      buildCreateUomItem(
        values.main_uom,
        factors.mainFactor,
        false,
        'Selling price'
      ),
    ];
  } else if (factors.caseKind === 'C') {
    if (factors.mainFactor === null) {
      throw new Error('Tablets per main unit must be a whole number >= 2.');
    }
    baseUomCode = values.tablet_uom.uom_code.trim();
    uoms = [
      buildCreateUomItem(values.tablet_uom, 1, true, 'Tablet price'),
      buildCreateUomItem(
        values.main_uom,
        factors.mainFactor,
        false,
        'Selling price'
      ),
    ];
  } else {
    if (
      factors.overflows ||
      factors.stripFactor === null ||
      factors.mainFactor === null
    ) {
      throw new Error('Invalid unit pack quantities.');
    }
    baseUomCode = values.tablet_uom.uom_code.trim();
    uoms = [
      buildCreateUomItem(values.tablet_uom, 1, true, 'Tablet price'),
      buildCreateUomItem(
        values.strip_uom,
        factors.stripFactor,
        false,
        'Strip price'
      ),
      buildCreateUomItem(
        values.main_uom,
        factors.mainFactor,
        false,
        'Selling price'
      ),
    ];
  }

  return {
    category_id: values.category_id.trim(),
    sku: values.sku.trim(),
    barcode: normalizeOptionalString(
      normalizeCatalogBarcodeInput(values.barcode)
    ),
    name: values.name.trim(),
    generic_name: normalizeOptionalString(values.generic_name),
    brand_name: normalizeOptionalString(values.brand_name),
    base_uom_code: baseUomCode,
    tax_rate: percentToTaxRateDto(values.tax_percent),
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
    barcode: normalizeOptionalString(
      normalizeCatalogBarcodeInput(values.barcode)
    ),
    name: values.name.trim(),
    generic_name: normalizeOptionalString(values.generic_name),
    brand_name: normalizeOptionalString(values.brand_name),
    tax_rate: percentToTaxRateDto(values.tax_percent),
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
