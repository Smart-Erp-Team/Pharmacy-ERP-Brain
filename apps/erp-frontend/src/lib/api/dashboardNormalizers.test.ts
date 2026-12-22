import { describe, expect, it } from 'vitest';
import type { NormalizedDashboardOverview } from '../../types/api';
import { normalizeDashboardOverview } from './dashboardNormalizers';
import { ContractValidationError } from './normalizers';

function expectInvalidResponse(fn: () => unknown, endpoint?: string): void {
  try {
    fn();
    expect.fail('Expected ContractValidationError to be thrown');
  } catch (error: unknown) {
    expect(error).toBeInstanceOf(ContractValidationError);
    if (error instanceof ContractValidationError) {
      expect(error.code).toBe('INVALID_RESPONSE');
      if (endpoint !== undefined) {
        expect(error.endpoint).toBe(endpoint);
      }
    }
  }
}

const VALID_CLOUD_OVERVIEW: NormalizedDashboardOverview = {
  runtime_mode: 'Cloud',
  branch_id: null,
  currency_code: 'EGP',
  as_of_business_date: '2026-12-08',
  today_sales_count: 23,
  today_gross_sales: 6925.5,
  today_refunded: 260.5,
  today_net_sales: 6665.0,
  month_sales_count: 510,
  month_gross_sales: 153130.75,
  month_refunded: 3730.25,
  month_net_sales: 149400.5,
  open_draft_orders_count: 3,
  pending_refund_returns_count: 3,
  active_products_count: 91,
  low_stock_count: 8,
  out_of_stock_count: 3,
  near_expiry_batches_count: 6,
  expired_batches_count: 2,
  pending_sync_outbox_count: 0,
  pending_sync_reconciliations_count: 0,
};

const VALID_BRANCH_LOCAL_OVERVIEW: NormalizedDashboardOverview = {
  ...VALID_CLOUD_OVERVIEW,
  runtime_mode: 'BranchLocal',
  branch_id: '11111111-2222-4111-8111-000000000001',
  pending_sync_outbox_count: 4,
};

const INTEGER_COUNT_FIELDS = [
  'today_sales_count',
  'month_sales_count',
  'open_draft_orders_count',
  'pending_refund_returns_count',
  'active_products_count',
  'low_stock_count',
  'out_of_stock_count',
  'near_expiry_batches_count',
  'expired_batches_count',
  'pending_sync_outbox_count',
  'pending_sync_reconciliations_count',
] as const;

const MONETARY_NUMBER_FIELDS = [
  'today_gross_sales',
  'today_refunded',
  'today_net_sales',
  'month_gross_sales',
  'month_refunded',
  'month_net_sales',
] as const;

describe('normalizeDashboardOverview', () => {
  it('accepts a valid Cloud overview with null branch_id', () => {
    const normalized = normalizeDashboardOverview(
      VALID_CLOUD_OVERVIEW,
      '/dashboard/overview'
    );
    expect(normalized).toEqual(VALID_CLOUD_OVERVIEW);
  });

  it('accepts a valid BranchLocal overview with UUID branch_id and pending outbox count', () => {
    const normalized = normalizeDashboardOverview(VALID_BRANCH_LOCAL_OVERVIEW);
    expect(normalized).toEqual(VALID_BRANCH_LOCAL_OVERVIEW);
  });

  it('accepts negative net sales when refunds exceed sales in the period', () => {
    const payload = {
      ...VALID_CLOUD_OVERVIEW,
      today_sales_count: 0,
      today_gross_sales: 0,
      today_refunded: 120.5,
      today_net_sales: -120.5,
      month_net_sales: -50.25,
    };

    expect(normalizeDashboardOverview(payload)).toEqual(payload);
  });

  it('rejects non-object payloads', () => {
    for (const invalid of [null, undefined, [], 'ok', 42, true]) {
      expectInvalidResponse(
        () => normalizeDashboardOverview(invalid, '/dashboard/overview'),
        '/dashboard/overview'
      );
    }
  });

  it('rejects invalid runtime_mode values', () => {
    expectInvalidResponse(
      () =>
        normalizeDashboardOverview(
          { ...VALID_CLOUD_OVERVIEW, runtime_mode: 'Hybrid' },
          '/dashboard/overview'
        ),
      '/dashboard/overview'
    );
  });

  it('rejects non-string/non-null branch_id values', () => {
    for (const badBranchId of [undefined, 123, {}, []]) {
      expectInvalidResponse(
        () =>
          normalizeDashboardOverview(
            { ...VALID_CLOUD_OVERVIEW, branch_id: badBranchId },
            '/dashboard/overview'
          ),
        '/dashboard/overview'
      );
    }
  });

  it('rejects missing or blank currency_code and as_of_business_date', () => {
    for (const field of ['currency_code', 'as_of_business_date'] as const) {
      for (const badValue of ['', '   ', null, undefined, 123]) {
        expectInvalidResponse(
          () =>
            normalizeDashboardOverview(
              { ...VALID_CLOUD_OVERVIEW, [field]: badValue },
              '/dashboard/overview'
            ),
          '/dashboard/overview'
        );
      }
    }
  });

  it.each(INTEGER_COUNT_FIELDS)(
    'rejects floats, negative numbers, string decimals, NaN, and null for %s',
    (field) => {
      for (const badValue of [
        1.5,
        -1,
        '5',
        Number.NaN,
        Number.POSITIVE_INFINITY,
        null,
        undefined,
      ]) {
        expectInvalidResponse(
          () =>
            normalizeDashboardOverview(
              { ...VALID_CLOUD_OVERVIEW, [field]: badValue },
              '/dashboard/overview'
            ),
          '/dashboard/overview'
        );
      }
    }
  );

  it.each(MONETARY_NUMBER_FIELDS)(
    'rejects string decimals, NaN, Infinity, and null for %s',
    (field) => {
      for (const badValue of [
        '100.00',
        Number.NaN,
        Number.POSITIVE_INFINITY,
        Number.NEGATIVE_INFINITY,
        null,
        undefined,
      ]) {
        expectInvalidResponse(
          () =>
            normalizeDashboardOverview(
              { ...VALID_CLOUD_OVERVIEW, [field]: badValue },
              '/dashboard/overview'
            ),
          '/dashboard/overview'
        );
      }
    }
  );
});

it.each(['2026-02-29', '12/01/2026', '2026-12-01T00:00:00Z'])(
  'rejects an invalid business date %s',
  (as_of_business_date) => {
    expectInvalidResponse(() =>
      normalizeDashboardOverview({
        ...VALID_CLOUD_OVERVIEW,
        as_of_business_date,
      })
    );
  }
);
