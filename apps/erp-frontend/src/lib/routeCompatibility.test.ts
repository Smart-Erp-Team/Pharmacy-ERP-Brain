import { describe, expect, it } from 'vitest';
import { resolvePostNodeSwitchPath } from './routeCompatibility';

describe('resolvePostNodeSwitchPath', () => {
  it('redirects BranchLocal POS (/sales-orders) to Overview (/) when switching to cloud', () => {
    expect(resolvePostNodeSwitchPath('/sales-orders', '', 'cloud')).toBe('/');
    expect(
      resolvePostNodeSwitchPath('/sales-orders/', '?resume=123', 'cloud')
    ).toBe('/');
  });

  it('redirects Cloud-only routes (/team, /audit, /ai) to Overview (/) when switching to branchLocal', () => {
    expect(resolvePostNodeSwitchPath('/team', '', 'branchLocal')).toBe('/');
    expect(
      resolvePostNodeSwitchPath('/team', '?tab=branches', 'branchLocal')
    ).toBe('/');
    expect(
      resolvePostNodeSwitchPath('/audit', '?tab=sync', 'branchLocal')
    ).toBe('/');
    expect(resolvePostNodeSwitchPath('/ai', '', 'branchLocal')).toBe('/');
    expect(
      resolvePostNodeSwitchPath('/ai', '?tab=forecasts', 'branchLocal')
    ).toBe('/');
    expect(resolvePostNodeSwitchPath('/ai', '?tab=approvals', 'cloud')).toBe(
      '/ai?tab=approvals'
    );
  });

  it('preserves shared routes and query strings across Cloud <-> BranchLocal switches', () => {
    expect(resolvePostNodeSwitchPath('/', '', 'cloud')).toBe('/');
    expect(
      resolvePostNodeSwitchPath('/products', '?search=panadol', 'cloud')
    ).toBe('/products?search=panadol');
    expect(
      resolvePostNodeSwitchPath(
        '/inventory',
        '?stock_status=LOW_STOCK',
        'branchLocal'
      )
    ).toBe('/inventory?stock_status=LOW_STOCK');
    expect(
      resolvePostNodeSwitchPath('/sales-invoices', '?tab=held', 'cloud')
    ).toBe('/sales-invoices?tab=held');
    expect(
      resolvePostNodeSwitchPath('/sales-invoices/inv-1', '', 'branchLocal')
    ).toBe('/sales-invoices/inv-1');
    expect(resolvePostNodeSwitchPath('/sales-returns/ret-1', '', 'cloud')).toBe(
      '/sales-returns/ret-1'
    );
    expect(resolvePostNodeSwitchPath('/sales-orders/ord-1', '', 'cloud')).toBe(
      '/sales-orders/ord-1'
    );
    expect(resolvePostNodeSwitchPath('/change-password', '', 'cloud')).toBe(
      '/change-password'
    );
  });

  it('keeps /login unchanged and falls back unknown routes to /', () => {
    expect(resolvePostNodeSwitchPath('/login', '', 'cloud')).toBe('/login');
    expect(resolvePostNodeSwitchPath('/login', '', 'branchLocal')).toBe(
      '/login'
    );
    expect(resolvePostNodeSwitchPath('/unknown-page', '', 'cloud')).toBe('/');
  });
});
