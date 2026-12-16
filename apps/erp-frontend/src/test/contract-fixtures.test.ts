// Owner: erp-frontend
import { describe, it, expect } from 'vitest';

import type {
  AddressDto,
  BatchQualityStatus,
  BranchDto,
  LocationType,
  NormalizedCurrentUser,
  NormalizedLoginResponse,
  NormalizedSalesInvoice,
  NormalizedSalesOrder,
  NormalizedSalesReturn,
  OrganizationDto,
  ProductDto,
  StockBalanceDto,
} from '../types/api';
import {
  normalizeAddress,
  normalizeCurrentUser,
  normalizeLoginResponse,
} from '../lib/api/normalizers';
import {
  normalizeSalesInvoice,
  normalizeSalesOrder,
  normalizeSalesReturn,
} from '../lib/api/salesNormalizers';

import branchFixture from '@contracts/fixtures/branch.json';
import organizationFixture from '@contracts/fixtures/organization.json';
import productFixture from '@contracts/fixtures/product.json';
import inventoryBalanceFixture from '@contracts/fixtures/inventory-balance.json';
import authTokenPairFixture from '@contracts/fixtures/auth-token-pair.json';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import salesOrderDraftFixture from '@contracts/fixtures/sales-order-draft.json';
import salesInvoiceCompletedFixture from '@contracts/fixtures/sales-invoice-completed.json';
import salesReturnFixture from '@contracts/fixtures/sales-return.json';

const LOCATION_TYPES: readonly LocationType[] = [
  'SELLABLE',
  'QUARANTINE',
  'DAMAGED',
  'SCRAP',
];

const QUALITY_STATUSES: readonly BatchQualityStatus[] = [
  'AVAILABLE',
  'QUARANTINED',
  'EXPIRED',
  'RECALLED',
];

function isLocationType(value: string): value is LocationType {
  return LOCATION_TYPES.some((item) => item === value);
}

function isBatchQualityStatus(value: string): value is BatchQualityStatus {
  return QUALITY_STATUSES.some((item) => item === value);
}

describe('Stage 1 Contract Fixtures Type & Runtime Conformance', () => {
  it('branch.json conforms to BranchDto and normalizes AddressDto', () => {
    const branch: BranchDto = branchFixture;
    const address: AddressDto = normalizeAddress(branch.address, 'branch.json');

    expect(branch.branch_id).toBeDefined();
    expect(branch.branch_code).toBe('MED-DT');
    expect(branch.is_active).toBe(true);
    expect(address.city).toBe('Cairo');
    expect(address.country_code).toBe('EG');
  });

  it('organization.json conforms to OrganizationDto', () => {
    const org: OrganizationDto = organizationFixture;

    expect(org.organization_id).toBeDefined();
    expect(org.organization_code).toBe('MEDCARE');
    expect(org.base_currency).toBe('EGP');
    expect(org.time_zone_id).toBe('Africa/Cairo');
    expect(org.enrollment_setup_state).toBe('PENDING');
  });

  it('product.json conforms to ProductDto with native numeric decimals', () => {
    const product: ProductDto = productFixture;
    const uoms = product.uoms ?? [];

    expect(product.product_id).toBeDefined();
    expect(product.sku).toBe('MED-AUG-1000');
    expect(uoms.length).toBeGreaterThan(0);

    const baseUom = uoms.find((u) => u.is_base);
    expect(baseUom).toBeDefined();
    expect(baseUom?.conversion_to_base).toBe(1);
    expect(baseUom?.sale_unit_price).toBe(10.5);
  });

  it('inventory-balance.json conforms to StockBalanceDto', () => {
    const { location_type, quality_status, ...rest } = inventoryBalanceFixture;
    if (!isLocationType(location_type)) {
      throw new Error(`Invalid location_type in fixture: ${location_type}`);
    }
    if (!isBatchQualityStatus(quality_status)) {
      throw new Error(`Invalid quality_status in fixture: ${quality_status}`);
    }

    const balance: StockBalanceDto = {
      ...rest,
      location_type,
      quality_status,
    };

    expect(balance.product_id).toBeDefined();
    expect(balance.on_hand_qty_base).toBe(280);
    expect(balance.available_qty_base).toBe(280);
    expect(balance.average_unit_cost).toBe(7.2);
    expect(balance.row_version).toBe(3);
  });

  it('auth-token-pair.json validates via normalizeLoginResponse', () => {
    const tokenPair: NormalizedLoginResponse = normalizeLoginResponse(
      authTokenPairFixture,
      'auth-token-pair.json'
    );

    expect(tokenPair.token_type).toBe('Bearer');
    expect(tokenPair.user.username).toBe('sarah.pharm@medcare.test');
    expect(tokenPair.user.role).toBe('Pharmacist');
    expect(tokenPair.user.scopes).toEqual([
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
      'return:read',
      'return:write',
      'purchasing:read',
      'purchasing:write',
    ]);
    expect(tokenPair.user.runtime_mode).toBe('Cloud');
    expect(tokenPair.key_id).toBe('7f3b9a12c4e84d5fa6b1c2d3e4f50617');
  });

  it('current-user-context.json validates via normalizeCurrentUser', () => {
    const ctx: NormalizedCurrentUser = normalizeCurrentUser(
      currentUserContextFixture,
      'current-user-context.json'
    );

    expect(ctx.username).toBe('admin@medcare.test');
    expect(ctx.role).toBe('Admin');
    expect(ctx.branch_scope).toBe('ALL');
    expect(ctx.runtime_mode).toBe('Cloud');
    expect(ctx.scopes).toContain('user:admin');
    expect(ctx.scopes).toContain('purchasing:read');
    expect(ctx.scopes).toContain('purchasing:write');
    expect(ctx.scopes).toContain('purchasing:admin');
  });
});

describe('Stage 2 Contract Fixtures Type & Runtime Conformance', () => {
  it('sales-order-draft.json validates via normalizeSalesOrder', () => {
    const order: NormalizedSalesOrder = normalizeSalesOrder(
      salesOrderDraftFixture,
      'sales-order-draft.json'
    );

    expect(order.sales_order_id).toBe('22222222-9999-4111-8111-000000000003');
    expect(order.order_no).toBe('POS-MED-DT-0003');
    expect(order.channel).toBe('POS');
    expect(order.order_status).toBe('DRAFT');
    expect(order.currency_code).toBe('EGP');
    expect(order.estimated_subtotal).toBe(3028.0);
    expect(order.estimated_tax_total).toBe(404.6);
    expect(order.estimated_grand_total).toBe(3432.6);
    expect(order.completed_at).toBeNull();
    expect(order.lines).toHaveLength(2);
    expect(order.lines[0]?.uom_code).toBe('BOX');
    expect(order.lines[0]?.quantity_base).toBe(14);
    expect(order.lines[1]?.tax_rate_snapshot).toBe(0.14);
  });

  it('sales-invoice-completed.json validates via normalizeSalesInvoice', () => {
    const invoice: NormalizedSalesInvoice = normalizeSalesInvoice(
      salesInvoiceCompletedFixture,
      'sales-invoice-completed.json'
    );

    expect(invoice.invoice_id).toBe('22222222-aaaa-4111-8111-000000000001');
    expect(invoice.invoice_no).toBe('INV-MED-DT-0001');
    expect(invoice.status).toBe('ISSUED');
    expect(invoice.payment_status).toBe('PAID');
    expect(invoice.grand_total).toBe(336.0);
    expect(invoice.paid_amount).toBe(336.0);
    expect(invoice.refunded_amount).toBe(0.0);
    expect(invoice.lines).toHaveLength(2);
    expect(invoice.payments).toHaveLength(1);
    expect(invoice.payments[0]?.method).toBe('CASH');
    expect(invoice.payments[0]?.cash_tendered_amount).toBe(400.0);
    expect(invoice.payments[0]?.change_amount).toBe(64.0);
    expect(invoice.refunds).toEqual([]);
  });

  it('sales-return.json validates via normalizeSalesReturn', () => {
    const salesReturn: NormalizedSalesReturn = normalizeSalesReturn(
      salesReturnFixture,
      'sales-return.json'
    );

    expect(salesReturn.return_id).toBe('22222222-eeee-4111-8111-000000000001');
    expect(salesReturn.return_no).toBe('RET-MED-DT-0001');
    expect(salesReturn.status).toBe('POSTED');
    expect(salesReturn.refund_status).toBe('REFUNDED');
    expect(salesReturn.refund_amount).toBe(138.0);
    expect(salesReturn.scrap_out_txn_id).toBeNull();
    expect(salesReturn.refund).not.toBeNull();
    expect(salesReturn.refund?.amount).toBe(138.0);
    expect(salesReturn.refund?.method).toBe('CASH');
    expect(salesReturn.lines).toHaveLength(1);
    expect(salesReturn.lines[0]?.quantity_base).toBe(14);
    expect(salesReturn.lines[0]?.disposition).toBe('RESTOCK');
  });
});
