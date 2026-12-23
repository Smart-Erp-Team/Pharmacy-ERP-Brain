import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import {
  formatNumericDisplay,
  type FormatNumericDisplayOptions,
} from '../../../lib/formatCurrencyAmount';
export { formatNumericDisplay, type FormatNumericDisplayOptions };
import { z } from 'zod';
import { ADJUSTMENTS_TXN_TYPES } from '../../../lib/api/catalogInventoryNormalizers';
import type {
  AdjustmentsTxnType,
  CreateInventoryAdjustmentLineRequest,
  CreateInventoryAdjustmentRequest,
  Product,
} from '../../../types/api';

export type ProductLotTrackingInfo = Pick<Product, 'lot_tracking_required'>;

export { ADJUSTMENTS_TXN_TYPES };
export const ADJUSTMENT_TXN_TYPES = ADJUSTMENTS_TXN_TYPES;

export const ADJUSTMENT_REASON_OTHER = 'OTHER' as const;
export const ADJUSTMENT_REASON_CODE_MAX_LENGTH = 40;

export interface AdjustmentReasonOption {
  readonly value: string;
  readonly label: string;
}

export const ADJUSTMENT_REASON_OPTIONS_BY_TYPE: Readonly<
  Record<AdjustmentsTxnType, readonly AdjustmentReasonOption[]>
> = {
  OPENING_BALANCE: [
    { value: 'INITIAL_COUNT', label: 'Initial opening stock count' },
    { value: 'INITIAL_STOCK', label: 'Initial stock' },
    { value: 'BRANCH_OPENING_STOCK', label: 'Branch opening stock' },
    { value: 'SYSTEM_MIGRATION_COUNT', label: 'Imported from previous system' },
    { value: ADJUSTMENT_REASON_OTHER, label: 'Other...' },
  ],
  ADJUSTMENT_IN: [
    { value: 'CYCLE_COUNT_SURPLUS', label: 'Found extra during count' },
    { value: 'ANNUAL_COUNT_SURPLUS', label: 'Annual count surplus' },
    { value: 'BRANCH_TRANSFER_IN', label: 'Transfer from another branch' },
    { value: 'FOUND_UNRECORDED_STOCK', label: 'Found unrecorded stock' },
    {
      value: 'SUPPLIER_BONUS_FREE_GOODS',
      label: 'Supplier bonus / free items',
    },
    { value: 'DATA_ENTRY_CORRECTION_IN', label: 'Fix earlier entry (+)' },
    { value: ADJUSTMENT_REASON_OTHER, label: 'Other...' },
  ],
  ADJUSTMENT_OUT: [
    { value: 'CYCLE_COUNT_SHORTAGE', label: 'Missing / short during count' },
    { value: 'ANNUAL_COUNT_SHORTAGE', label: 'Annual count shortage' },
    { value: 'BRANCH_TRANSFER_OUT', label: 'Transfer to another branch' },
    { value: 'EXPIRED_STOCK_REMOVAL', label: 'Expired' },
    { value: 'DAMAGED_IN_STORE', label: 'Damaged in store' },
    { value: 'COLD_CHAIN_BREACH', label: 'Cold-chain breach' },
    { value: 'MANUFACTURER_RECALL', label: 'Manufacturer recall' },
    { value: 'THEFT_OR_LOSS', label: 'Theft / loss' },
    { value: 'INTERNAL_PHARMACY_USE', label: 'Internal use' },
    { value: 'DATA_ENTRY_CORRECTION_OUT', label: 'Fix earlier entry (-)' },
    { value: ADJUSTMENT_REASON_OTHER, label: 'Other...' },
  ],
  REVERSAL: [
    { value: '', label: 'None (Optional)' },
    { value: 'REVERSAL_ENTRY_ERROR', label: 'Entered by mistake' },
    {
      value: 'DUPLICATE_POSTING_REVERSAL',
      label: 'Duplicate entry',
    },
    { value: 'AUDIT_CORRECTION', label: 'Audit correction' },
    { value: ADJUSTMENT_REASON_OTHER, label: 'Other...' },
  ],
};

export const WRITE_OFF_REASON_VALUES: ReadonlySet<string> = new Set([
  'EXPIRED_STOCK_REMOVAL',
  'DAMAGED_IN_STORE',
  'COLD_CHAIN_BREACH',
  'MANUFACTURER_RECALL',
  'THEFT_OR_LOSS',
  'INTERNAL_PHARMACY_USE',
  ADJUSTMENT_REASON_OTHER,
]);

export function getAdjustmentReasonSelectOptions(
  transactionType: AdjustmentsTxnType
): readonly AdjustmentReasonOption[] {
  const presets = ADJUSTMENT_REASON_OPTIONS_BY_TYPE[transactionType];
  if (transactionType === 'REVERSAL') {
    return presets;
  }
  return [{ value: '', label: 'Select a reason...' }, ...presets];
}

export function isValidAdjustmentReasonChoiceForType(
  transactionType: AdjustmentsTxnType,
  value: string
): boolean {
  const trimmed = value.trim();
  if (!trimmed) {
    return true;
  }
  return ADJUSTMENT_REASON_OPTIONS_BY_TYPE[transactionType].some(
    (option) => option.value === trimmed
  );
}

const DECIMAL_INPUT_PATTERN = /^-?(?:\d+(?:\.\d+)?|\.\d+)$/;
const ISO_DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/;
const UUID_SCHEMA = z.guid();
const MONEY_OR_QTY_MAX_DECIMALS = 4;
const MONEY_OR_QTY_MAX_INT_DIGITS = 14;
const MONEY_OR_QTY_MAX_LABEL = '99999999999999.9999';

function countDecimalPlaces(raw: string): number {
  const trimmed = raw.trim();
  const dotIndex = trimmed.indexOf('.');
  return dotIndex === -1 ? 0 : trimmed.length - dotIndex - 1;
}

function exceedsMaxIntegerDigits(raw: string, maxIntDigits: number): boolean {
  const trimmed = raw.trim().replace(/^-/, '');
  const dotIndex = trimmed.indexOf('.');
  const rawIntPart = dotIndex === -1 ? trimmed : trimmed.slice(0, dotIndex);
  const significantIntPart = rawIntPart.replace(/^0+/, '');
  return significantIntPart.length > maxIntDigits;
}

/**
 * Normalizes optional batch strings so lowercase `"non-lot"` becomes `"NON-LOT"`
 * (or `null` when empty), preventing backend case mismatch errors.
 */
function normalizeBatchNumberForPayload(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) {
    return null;
  }
  return trimmed.toUpperCase() === 'NON-LOT' ? 'NON-LOT' : trimmed;
}

/**
 * Parses a numeric input string into a native finite JavaScript `number`.
 * Rejects empty strings, `-0`, `NaN`, `Infinity`, and non-decimal formats.
 */
export function parseFiniteNumber(value: string): number | null {
  const trimmed = value.trim();
  if (!DECIMAL_INPUT_PATTERN.test(trimmed)) {
    return null;
  }

  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed)) {
    return null;
  }

  // Reject negative zero (-0, -0.0, etc.)
  if (trimmed.startsWith('-') && parsed === 0) {
    return null;
  }

  return parsed === 0 ? 0 : parsed;
}

/**
 * Validates that a string is a real calendar date in `YYYY-MM-DD` format.
 */
export function isValidIsoDate(value: string): boolean {
  const trimmed = value.trim();
  if (!ISO_DATE_PATTERN.test(trimmed)) {
    return false;
  }

  const [yearStr, monthStr, dayStr] = trimmed.split('-');
  const year = Number(yearStr);
  const month = Number(monthStr);
  const day = Number(dayStr);
  const parsed = new Date(Date.UTC(year, month - 1, day));

  return (
    parsed.getUTCFullYear() === year &&
    parsed.getUTCMonth() === month - 1 &&
    parsed.getUTCDate() === day
  );
}

export function formatUnitCost(value: number | null | undefined): string {
  return formatNumericDisplay(value, { minDecimals: 2, maxDecimals: 4 });
}

export const inventoryAdjustmentLineSchema = z.object({
  product_id: z.string().trim(),
  product_uom_id: z.string().trim(),
  location_id: z.string().trim(),
  batch_number: z
    .string()
    .trim()
    .max(80, 'Batch number must be at most 80 characters'),
  manufactured_on: z.string().trim(),
  expires_on: z.string().trim(),
  entered_qty: z.string().trim(),
  unit_cost_entered: z.string().trim(),
});

export type InventoryAdjustmentLineFormValues = z.infer<
  typeof inventoryAdjustmentLineSchema
>;

export const DEFAULT_ADJUSTMENT_LINE: InventoryAdjustmentLineFormValues = {
  product_id: '',
  product_uom_id: '',
  location_id: '',
  batch_number: '',
  manufactured_on: '',
  expires_on: '',
  entered_qty: '',
  unit_cost_entered: '',
};

export function createEmptyAdjustmentLine(): InventoryAdjustmentLineFormValues {
  return { ...DEFAULT_ADJUSTMENT_LINE };
}

export function createInventoryAdjustmentFormSchema(
  productsById: ReadonlyMap<string, ProductLotTrackingInfo> = new Map()
) {
  return z
    .object({
      transaction_type: z.enum(ADJUSTMENTS_TXN_TYPES),
      reason_code: z
        .string()
        .trim()
        .max(
          ADJUSTMENT_REASON_CODE_MAX_LENGTH,
          `Reason code must be at most ${ADJUSTMENT_REASON_CODE_MAX_LENGTH} characters`
        ),
      custom_reason: z
        .string()
        .trim()
        .max(
          ADJUSTMENT_REASON_CODE_MAX_LENGTH,
          `Custom reason must be at most ${ADJUSTMENT_REASON_CODE_MAX_LENGTH} characters`
        )
        .optional(),
      note: z.string().trim().max(500, 'Note must be at most 500 characters'),
      reverses_inventory_txn_id: z.string().trim(),
      lines: z.array(inventoryAdjustmentLineSchema),
    })
    .superRefine((values, ctx) => {
      const reasonChoice = values.reason_code.trim();
      const customReason = (values.custom_reason ?? '').trim();

      if (values.transaction_type === 'REVERSAL') {
        if (reasonChoice === ADJUSTMENT_REASON_OTHER) {
          if (!customReason) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['custom_reason'],
              message: 'Custom reason code is required when Other is selected',
            });
          } else if (customReason.toUpperCase() === ADJUSTMENT_REASON_OTHER) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['custom_reason'],
              message: 'Enter a specific reason code instead of OTHER',
            });
          }
        }
        const targetId = values.reverses_inventory_txn_id.trim();
        if (!targetId) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['reverses_inventory_txn_id'],
            message: 'Original transaction ID is required for a reversal',
          });
        } else if (!UUID_SCHEMA.safeParse(targetId).success) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['reverses_inventory_txn_id'],
            message: 'Original transaction ID must be a valid UUID',
          });
        }
        return;
      }

      if (!reasonChoice) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['reason_code'],
          message: 'Reason code is required',
        });
      } else if (reasonChoice === ADJUSTMENT_REASON_OTHER) {
        if (!customReason) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['custom_reason'],
            message: 'Custom reason code is required when Other is selected',
          });
        } else if (customReason.toUpperCase() === ADJUSTMENT_REASON_OTHER) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['custom_reason'],
            message: 'Enter a specific reason code instead of OTHER',
          });
        }
      }

      if (values.lines.length === 0) {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          path: ['lines'],
          message: 'At least one adjustment line is required',
        });
        return;
      }

      const requiresUnitCost =
        values.transaction_type === 'OPENING_BALANCE' ||
        values.transaction_type === 'ADJUSTMENT_IN';
      const seenOpeningKeys = new Map<string, number>();

      values.lines.forEach((line, index) => {
        const productId = line.product_id.trim();
        if (!productId) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'product_id'],
            message: 'Product is required',
          });
        }

        if (!line.product_uom_id.trim()) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'product_uom_id'],
            message: 'Unit of measure is required',
          });
        }

        if (!line.location_id.trim()) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'location_id'],
            message: 'Location is required',
          });
        }

        const batchNumber = line.batch_number.trim();
        const manufacturedOn = line.manufactured_on.trim();
        const expiresOn = line.expires_on.trim();
        const manufacturedValid =
          manufacturedOn.length === 0 || isValidIsoDate(manufacturedOn);
        const expiresValid =
          expiresOn.length === 0 || isValidIsoDate(expiresOn);

        const product = productId ? productsById.get(productId) : undefined;
        if (product?.lot_tracking_required === true) {
          if (!batchNumber) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'batch_number'],
              message: 'Batch number is required for lot-tracked products',
            });
          } else if (batchNumber.toUpperCase() === 'NON-LOT') {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'batch_number'],
              message:
                'NON-LOT is reserved and cannot be used for lot-tracked products',
            });
          }

          if (!expiresOn) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'expires_on'],
              message: 'Expiry date is required for lot-tracked products',
            });
          }
        } else if (product?.lot_tracking_required === false) {
          if (
            batchNumber.length > 0 &&
            batchNumber.toUpperCase() !== 'NON-LOT'
          ) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'batch_number'],
              message:
                'Batch number must be empty or NON-LOT for non-lot products',
            });
          }

          if (manufacturedOn.length > 0) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'manufactured_on'],
              message: 'Manufactured date must be empty for non-lot products',
            });
          }

          if (expiresOn.length > 0) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'expires_on'],
              message: 'Expiry date must be empty for non-lot products',
            });
          }
        }

        if (!manufacturedValid) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'manufactured_on'],
            message: 'Manufactured date must be a valid YYYY-MM-DD date',
          });
        } else if (manufacturedOn > getTodayLocalIsoDate()) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'manufactured_on'],
            message: 'Manufactured date cannot be in the future',
          });
        }

        if (!expiresValid) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'expires_on'],
            message: 'Expiry date must be a valid YYYY-MM-DD date',
          });
        }

        if (
          manufacturedOn.length > 0 &&
          expiresOn.length > 0 &&
          manufacturedValid &&
          expiresValid &&
          expiresOn < manufacturedOn
        ) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'expires_on'],
            message: 'Expiry date cannot be earlier than manufactured date',
          });
        }

        const qtyRaw = line.entered_qty.trim();
        if (!qtyRaw) {
          ctx.addIssue({
            code: z.ZodIssueCode.custom,
            path: ['lines', index, 'entered_qty'],
            message: 'Quantity is required',
          });
        } else {
          const parsedQty = parseFiniteNumber(qtyRaw);
          if (parsedQty === null || parsedQty <= 0) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'entered_qty'],
              message: 'Quantity must be greater than 0',
            });
          } else if (countDecimalPlaces(qtyRaw) > MONEY_OR_QTY_MAX_DECIMALS) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'entered_qty'],
              message: `Quantity supports at most ${MONEY_OR_QTY_MAX_DECIMALS} decimal places`,
            });
          } else if (
            exceedsMaxIntegerDigits(qtyRaw, MONEY_OR_QTY_MAX_INT_DIGITS)
          ) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'entered_qty'],
              message: `Quantity must not exceed ${MONEY_OR_QTY_MAX_LABEL}`,
            });
          }
        }

        const costRaw = line.unit_cost_entered.trim();
        if (requiresUnitCost) {
          if (!costRaw) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'unit_cost_entered'],
              message: 'Unit cost is required for stock-in adjustments',
            });
          } else {
            const parsedCost = parseFiniteNumber(costRaw);
            if (parsedCost === null || parsedCost < 0) {
              ctx.addIssue({
                code: z.ZodIssueCode.custom,
                path: ['lines', index, 'unit_cost_entered'],
                message: 'Unit cost must be 0 or greater',
              });
            } else if (
              countDecimalPlaces(costRaw) > MONEY_OR_QTY_MAX_DECIMALS
            ) {
              ctx.addIssue({
                code: z.ZodIssueCode.custom,
                path: ['lines', index, 'unit_cost_entered'],
                message: `Unit cost supports at most ${MONEY_OR_QTY_MAX_DECIMALS} decimal places`,
              });
            } else if (
              exceedsMaxIntegerDigits(costRaw, MONEY_OR_QTY_MAX_INT_DIGITS)
            ) {
              ctx.addIssue({
                code: z.ZodIssueCode.custom,
                path: ['lines', index, 'unit_cost_entered'],
                message: `Unit cost must not exceed ${MONEY_OR_QTY_MAX_LABEL}`,
              });
            }
          }
        } else if (costRaw) {
          const parsedCost = parseFiniteNumber(costRaw);
          if (parsedCost === null || parsedCost < 0) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'unit_cost_entered'],
              message: 'Unit cost must be 0 or greater',
            });
          } else if (countDecimalPlaces(costRaw) > MONEY_OR_QTY_MAX_DECIMALS) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'unit_cost_entered'],
              message: `Unit cost supports at most ${MONEY_OR_QTY_MAX_DECIMALS} decimal places`,
            });
          } else if (
            exceedsMaxIntegerDigits(costRaw, MONEY_OR_QTY_MAX_INT_DIGITS)
          ) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'unit_cost_entered'],
              message: `Unit cost must not exceed ${MONEY_OR_QTY_MAX_LABEL}`,
            });
          }
        }

        if (
          values.transaction_type === 'OPENING_BALANCE' &&
          productId &&
          line.location_id.trim()
        ) {
          const normalizedBatch =
            product?.lot_tracking_required === false
              ? 'NON-LOT'
              : (normalizeBatchNumberForPayload(batchNumber) ?? 'NON-LOT');
          const key =
            normalizedBatch === 'NON-LOT'
              ? `${productId}|${line.location_id.trim()}|NON-LOT`
              : `${productId}|${line.location_id.trim()}|${normalizedBatch.toUpperCase()}|${expiresOn}`;
          const firstIndex = seenOpeningKeys.get(key);
          if (firstIndex !== undefined) {
            ctx.addIssue({
              code: z.ZodIssueCode.custom,
              path: ['lines', index, 'product_id'],
              message: `Duplicate opening balance line (matches line ${firstIndex + 1}). Combine quantities into one line.`,
            });
          } else {
            seenOpeningKeys.set(key, index);
          }
        }
      });
    });
}

export const inventoryAdjustmentFormSchema =
  createInventoryAdjustmentFormSchema(new Map());

export type InventoryAdjustmentFormValues = z.infer<
  typeof inventoryAdjustmentFormSchema
>;

export const DEFAULT_ADJUSTMENT_FORM_VALUES: InventoryAdjustmentFormValues = {
  transaction_type: 'ADJUSTMENT_IN',
  reason_code: '',
  custom_reason: '',
  note: '',
  reverses_inventory_txn_id: '',
  lines: [{ ...DEFAULT_ADJUSTMENT_LINE }],
};

function normalizeOptionalString(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

export function resolveAdjustmentReasonCodeForPayload(
  values: Pick<InventoryAdjustmentFormValues, 'reason_code' | 'custom_reason'>
): string | null {
  const reasonChoice = values.reason_code.trim();
  const rawReason =
    reasonChoice === ADJUSTMENT_REASON_OTHER
      ? (values.custom_reason ?? '').trim()
      : reasonChoice;
  if (!rawReason || rawReason.toUpperCase() === ADJUSTMENT_REASON_OTHER) {
    return null;
  }
  return rawReason;
}

export function toCreateInventoryAdjustmentPayload(
  values: InventoryAdjustmentFormValues,
  branchId: string
): CreateInventoryAdjustmentRequest {
  const normalizedBranchId = branchId.trim();
  const reasonCode = resolveAdjustmentReasonCodeForPayload(values);
  const note = normalizeOptionalString(values.note);

  if (values.transaction_type === 'REVERSAL') {
    return {
      branch_id: normalizedBranchId,
      transaction_type: 'REVERSAL',
      reason_code: reasonCode,
      note,
      reverses_inventory_txn_id: normalizeOptionalString(
        values.reverses_inventory_txn_id
      ),
      lines: null,
    };
  }

  const includesUnitCost =
    values.transaction_type === 'OPENING_BALANCE' ||
    values.transaction_type === 'ADJUSTMENT_IN';

  const lines: CreateInventoryAdjustmentLineRequest[] = values.lines.map(
    (line) => {
      const parsedQty = parseFiniteNumber(line.entered_qty);
      const parsedCost = includesUnitCost
        ? parseFiniteNumber(line.unit_cost_entered)
        : null;

      return {
        product_id: line.product_id.trim(),
        product_uom_id: line.product_uom_id.trim(),
        location_id: line.location_id.trim(),
        batch_number: normalizeBatchNumberForPayload(line.batch_number),
        manufactured_on: normalizeOptionalString(line.manufactured_on),
        expires_on: normalizeOptionalString(line.expires_on),
        entered_qty: parsedQty ?? 0,
        unit_cost_entered: includesUnitCost ? parsedCost : null,
      };
    }
  );

  return {
    branch_id: normalizedBranchId,
    transaction_type: values.transaction_type,
    reason_code: reasonCode,
    note,
    reverses_inventory_txn_id: null,
    lines,
  };
}
