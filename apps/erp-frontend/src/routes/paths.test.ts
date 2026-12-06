import { describe, expect, it } from 'vitest';
import {
  buildSalesInvoiceDetailPath,
  buildSalesOrderDetailPath,
  buildSalesReturnDetailPath,
  PATHS,
  resolveRedirectPath,
} from './paths';

describe('PATHS Stage 2 constants', () => {
  it('exposes the 6 reserved Stage 2 sales route constants', () => {
    expect(PATHS.SALES_ORDERS).toBe('/sales-orders');
    expect(PATHS.SALES_ORDER_DETAIL).toBe('/sales-orders/:id');
    expect(PATHS.SALES_INVOICES).toBe('/sales-invoices');
    expect(PATHS.SALES_INVOICE_DETAIL).toBe('/sales-invoices/:id');
    expect(PATHS.SALES_RETURNS).toBe('/sales-returns');
    expect(PATHS.SALES_RETURN_DETAIL).toBe('/sales-returns/:id');
  });
});

describe('Stage 2 detail path builders', () => {
  it('builds sales order, invoice, and return detail paths for plain ids', () => {
    expect(buildSalesOrderDetailPath('order-0001')).toBe(
      '/sales-orders/order-0001'
    );
    expect(buildSalesInvoiceDetailPath('inv-0002')).toBe(
      '/sales-invoices/inv-0002'
    );
    expect(buildSalesReturnDetailPath('ret-0003')).toBe(
      '/sales-returns/ret-0003'
    );
  });

  it('URL-encodes reserved characters in ids', () => {
    expect(buildSalesOrderDetailPath('ord/1 2?a=b#c')).toBe(
      '/sales-orders/ord%2F1%202%3Fa%3Db%23c'
    );
    expect(buildSalesInvoiceDetailPath('inv/2026%01')).toBe(
      '/sales-invoices/inv%2F2026%2501'
    );
    expect(buildSalesReturnDetailPath('ret+1/2')).toBe(
      '/sales-returns/ret%2B1%2F2'
    );
  });
});

describe('resolveRedirectPath', () => {
  it('returns the requested path with its search and hash', () => {
    expect(
      resolveRedirectPath({
        from: { pathname: '/inventory', search: '?page=2', hash: '#row' },
      })
    ).toBe('/inventory?page=2#row');
  });

  it('accepts Stage 2 deep links with optional search and hash', () => {
    expect(
      resolveRedirectPath({
        from: {
          pathname: buildSalesOrderDetailPath('ord-0003'),
          search: '?branch=br-1',
          hash: '#lines',
        },
      })
    ).toBe('/sales-orders/ord-0003?branch=br-1#lines');
    expect(
      resolveRedirectPath({
        from: {
          pathname: buildSalesInvoiceDetailPath('inv-0001'),
          search: '?tab=payments',
        },
      })
    ).toBe('/sales-invoices/inv-0001?tab=payments');
    expect(
      resolveRedirectPath({
        from: {
          pathname: buildSalesReturnDetailPath('ret-0001'),
          hash: '#refunds',
        },
      })
    ).toBe('/sales-returns/ret-0001#refunds');
  });

  it('falls back to home for missing or malformed state', () => {
    expect(resolveRedirectPath(undefined)).toBe(PATHS.HOME);
    expect(resolveRedirectPath({ from: { pathname: 'inventory' } })).toBe(
      PATHS.HOME
    );
    expect(resolveRedirectPath({ from: { pathname: 42 } })).toBe(PATHS.HOME);
  });

  it('rejects protocol-relative and login destinations', () => {
    expect(resolveRedirectPath({ from: { pathname: '//evil.example' } })).toBe(
      PATHS.HOME
    );
    expect(resolveRedirectPath({ from: { pathname: '/\\evil.example' } })).toBe(
      PATHS.HOME
    );
    expect(resolveRedirectPath({ from: { pathname: PATHS.LOGIN } })).toBe(
      PATHS.HOME
    );
  });
});
