/**
 * Pharmacy ERP — Dashboard Overview Runtime Contract Normalizer (Stage 2)
 *
 * Validates and normalizes `DashboardOverviewDto` (`GET /api/v1/dashboard/overview`)
 * against `/contracts/openapi.erp.yaml`.
 *
 * Architectural invariant:
 *  - Imports primitive guards & shared helpers from `./normalizers`.
 *  - Enforces native JSON `number` for all counts and monetary amounts (rejects strings).
 *  - NEVER imports `client.ts` (zero circular imports).
 */

import type {
  DashboardOverview,
  NormalizedDashboardOverview,
} from '../../types/api';
import {
  ContractValidationError,
  isErpRuntimeMode,
  isPlainRecord,
  requireEnum,
  requireInteger,
  requireNullableString,
  requireNumber,
  requireString,
  validateCalendarDay,
} from './normalizers';

export type { DashboardOverview, NormalizedDashboardOverview };

function formatValidationMessage(
  fieldPath: string,
  reason: string,
  endpoint?: string
): string {
  const prefix = endpoint ? `${endpoint}: ` : '';
  return `${prefix}Expected valid "${fieldPath}" (${reason}).`;
}

function requireNonNegativeInteger(
  record: Record<string, unknown>,
  field: string,
  endpoint?: string
): number {
  const value = requireInteger(record, field, endpoint);
  if (value < 0) {
    throw new ContractValidationError(
      formatValidationMessage(
        field,
        'must be a non-negative integer',
        endpoint
      ),
      endpoint
    );
  }
  return value;
}

/**
 * Validates and normalizes a `DashboardOverviewDto` payload returned by
 * `GET /api/v1/dashboard/overview`.
 */
export function normalizeDashboardOverview(
  raw: unknown,
  endpoint?: string
): NormalizedDashboardOverview {
  if (!isPlainRecord(raw)) {
    throw new ContractValidationError(
      formatValidationMessage(
        'DashboardOverviewDto',
        'must be a JSON object',
        endpoint
      ),
      endpoint
    );
  }

  return {
    runtime_mode: requireEnum(raw, 'runtime_mode', isErpRuntimeMode, endpoint),
    branch_id: requireNullableString(raw, 'branch_id', endpoint),
    currency_code: requireString(raw, 'currency_code', endpoint),
    as_of_business_date: validateCalendarDay(
      requireString(raw, 'as_of_business_date', endpoint),
      'as_of_business_date',
      endpoint
    ),
    today_sales_count: requireNonNegativeInteger(
      raw,
      'today_sales_count',
      endpoint
    ),
    today_gross_sales: requireNumber(raw, 'today_gross_sales', endpoint),
    today_refunded: requireNumber(raw, 'today_refunded', endpoint),
    today_net_sales: requireNumber(raw, 'today_net_sales', endpoint),
    month_sales_count: requireNonNegativeInteger(
      raw,
      'month_sales_count',
      endpoint
    ),
    month_gross_sales: requireNumber(raw, 'month_gross_sales', endpoint),
    month_refunded: requireNumber(raw, 'month_refunded', endpoint),
    month_net_sales: requireNumber(raw, 'month_net_sales', endpoint),
    open_draft_orders_count: requireNonNegativeInteger(
      raw,
      'open_draft_orders_count',
      endpoint
    ),
    pending_refund_returns_count: requireNonNegativeInteger(
      raw,
      'pending_refund_returns_count',
      endpoint
    ),
    active_products_count: requireNonNegativeInteger(
      raw,
      'active_products_count',
      endpoint
    ),
    low_stock_count: requireNonNegativeInteger(
      raw,
      'low_stock_count',
      endpoint
    ),
    out_of_stock_count: requireNonNegativeInteger(
      raw,
      'out_of_stock_count',
      endpoint
    ),
    near_expiry_batches_count: requireNonNegativeInteger(
      raw,
      'near_expiry_batches_count',
      endpoint
    ),
    expired_batches_count: requireNonNegativeInteger(
      raw,
      'expired_batches_count',
      endpoint
    ),
    pending_sync_outbox_count: requireNonNegativeInteger(
      raw,
      'pending_sync_outbox_count',
      endpoint
    ),
    pending_sync_reconciliations_count: requireNonNegativeInteger(
      raw,
      'pending_sync_reconciliations_count',
      endpoint
    ),
  };
}
