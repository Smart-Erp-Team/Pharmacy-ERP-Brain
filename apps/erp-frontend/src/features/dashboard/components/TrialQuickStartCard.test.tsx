/** @vitest-environment jsdom */
import { cleanup, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { TrialQuickStartCard } from './TrialQuickStartCard';

const BASE_OVERVIEW: NormalizedDashboardOverview = {
  runtime_mode: 'Cloud',
  branch_id: null,
  currency_code: 'EGP',
  as_of_business_date: '2026-12-08',
  today_sales_count: 0,
  today_gross_sales: 0,
  today_refunded: 0,
  today_net_sales: 0,
  month_sales_count: 0,
  month_gross_sales: 0,
  month_refunded: 0,
  month_net_sales: 0,
  open_draft_orders_count: 0,
  pending_refund_returns_count: 0,
  active_products_count: 0,
  low_stock_count: 0,
  out_of_stock_count: 0,
  near_expiry_batches_count: 0,
  expired_batches_count: 0,
  pending_sync_outbox_count: 0,
  pending_sync_reconciliations_count: 0,
};

afterEach(() => {
  cleanup();
});

describe('TrialQuickStartCard', () => {
  it('renders 4 onboarding steps with Cloud hints for Branch Terminal steps and marks completed steps', () => {
    const onDismiss = vi.fn();
    renderWithProviders(
      <TrialQuickStartCard
        overview={{
          ...BASE_OVERVIEW,
          active_products_count: 12,
          month_sales_count: 0,
        }}
        runtime="Cloud"
        productsPath="/products"
        inventoryPath="/inventory"
        salesOrdersPath="/sales-orders"
        employeesPath="/employees"
        onDismiss={onDismiss}
      />
    );

    expect(screen.getByText('Quick start checklist')).toBeDefined();
    expect(screen.getByText(/1 of 4 done/)).toBeDefined();
    expect(screen.getAllByText('Open on a Branch Terminal')).toHaveLength(2);
    expect(
      screen.getByRole('link', { name: /Manage Staff/i }).getAttribute('href')
    ).toBe('/employees');
    expect(screen.queryByRole('link', { name: /Add Medicine/i })).toBeNull();
  });

  it('links to opening stock and POS on BranchLocal and calls onDismiss', async () => {
    const user = userEvent.setup();
    const onDismiss = vi.fn();
    renderWithProviders(
      <TrialQuickStartCard
        overview={BASE_OVERVIEW}
        runtime="BranchLocal"
        productsPath="/products"
        inventoryPath="/inventory"
        salesOrdersPath="/sales-orders"
        employeesPath="/employees"
        onDismiss={onDismiss}
      />
    );

    expect(
      screen.getByRole('link', { name: /Add Medicine/i }).getAttribute('href')
    ).toBe('/products?action=create');
    expect(
      screen.getByRole('link', { name: /Add Stock/i }).getAttribute('href')
    ).toBe('/inventory?tab=adjustments');
    expect(
      screen.getByRole('link', { name: /Open POS/i }).getAttribute('href')
    ).toBe('/sales-orders');

    const list = screen.getByRole('list');
    expect(within(list).getAllByRole('listitem')).toHaveLength(4);

    await user.click(screen.getByRole('button', { name: 'Dismiss' }));
    expect(onDismiss).toHaveBeenCalledTimes(1);
  });
});
