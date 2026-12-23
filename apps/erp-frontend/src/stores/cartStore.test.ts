/** @vitest-environment jsdom */
import { beforeEach, describe, expect, it } from 'vitest';
import { posSessionStorage } from '../lib/api/posSessionStorage';
import {
  calculateCartPreview,
  calculateCartPreviewTotals,
  useCartStore,
  type CartItem,
} from './cartStore';

const USER_ID = '11111111-4444-4111-8111-000000000005';
const OTHER_USER_ID = '11111111-4444-4111-8111-000000000006';
const BRANCH_DT = '11111111-2222-4111-8111-000000000001';
const BRANCH_NS = '11111111-2222-4111-8111-000000000002';

const AMOX_BOX: CartItem = {
  productId: '22222222-1111-4111-8111-000000000001',
  productUomId: '33333333-1111-4111-8111-000000000001',
  productName: 'Amoxicillin 500mg',
  uomName: 'Box',
  sku: 'AMX-500',
  quantity: 2,
  unitPrice: 45.5,
};

const AMOX_STRIP: CartItem = {
  ...AMOX_BOX,
  productUomId: '33333333-1111-4111-8111-000000000002',
  uomName: 'Strip',
  quantity: 1,
  unitPrice: 15.25,
};

beforeEach(() => {
  window.sessionStorage.clear();
  posSessionStorage.clearAllPosSessionStorage();
  useCartStore.setState({
    userId: null,
    branchId: null,
    items: [],
  });
});

describe('useCartStore', () => {
  it('merges identical productId + productUomId rows and keeps distinct UOMs separate', () => {
    useCartStore.getState().setScope(USER_ID, BRANCH_DT);

    expect(useCartStore.getState().addItem(AMOX_BOX)).toBe(true);
    expect(useCartStore.getState().addItem({ ...AMOX_BOX, quantity: 3 })).toBe(
      true
    );
    expect(useCartStore.getState().addItem(AMOX_STRIP)).toBe(true);

    const items = useCartStore.getState().items;
    expect(items).toHaveLength(2);
    expect(items[0]?.quantity).toBe(5);
    expect(items[1]?.productUomId).toBe(AMOX_STRIP.productUomId);
    expect(items[1]?.quantity).toBe(1);
  });

  it('rejects non-positive, NaN, or infinite quantities and invalid unit prices', () => {
    useCartStore.getState().setScope(USER_ID, BRANCH_DT);

    expect(useCartStore.getState().addItem({ ...AMOX_BOX, quantity: 0 })).toBe(
      false
    );
    expect(useCartStore.getState().addItem({ ...AMOX_BOX, quantity: -2 })).toBe(
      false
    );
    expect(
      useCartStore.getState().addItem({ ...AMOX_BOX, quantity: Number.NaN })
    ).toBe(false);
    expect(
      useCartStore
        .getState()
        .addItem({ ...AMOX_BOX, quantity: Number.POSITIVE_INFINITY })
    ).toBe(false);
    expect(
      useCartStore.getState().addItem({ ...AMOX_BOX, unitPrice: -10 })
    ).toBe(false);
    expect(useCartStore.getState().items).toHaveLength(0);

    expect(useCartStore.getState().addItem(AMOX_BOX)).toBe(true);
    expect(
      useCartStore
        .getState()
        .updateQuantity(AMOX_BOX.productId, AMOX_BOX.productUomId, 0)
    ).toBe(false);
    expect(
      useCartStore
        .getState()
        .updateQuantity(AMOX_BOX.productId, AMOX_BOX.productUomId, -1)
    ).toBe(false);
    expect(
      useCartStore
        .getState()
        .updateQuantity(AMOX_BOX.productId, AMOX_BOX.productUomId, Number.NaN)
    ).toBe(false);
    expect(useCartStore.getState().items[0]?.quantity).toBe(2);
  });

  it('updates quantity, removes rows, and clears cart immutably', () => {
    useCartStore.getState().setScope(USER_ID, BRANCH_DT);
    useCartStore.getState().addItem(AMOX_BOX);
    useCartStore.getState().addItem(AMOX_STRIP);

    const beforeUpdate = useCartStore.getState().items;
    expect(
      useCartStore
        .getState()
        .updateQuantity(AMOX_BOX.productId, AMOX_BOX.productUomId, 4)
    ).toBe(true);
    const afterUpdate = useCartStore.getState().items;
    expect(afterUpdate).not.toBe(beforeUpdate);
    expect(afterUpdate[0]?.quantity).toBe(4);

    useCartStore
      .getState()
      .removeItem(AMOX_BOX.productId, AMOX_BOX.productUomId);
    expect(useCartStore.getState().items).toHaveLength(1);
    expect(useCartStore.getState().items[0]?.productUomId).toBe(
      AMOX_STRIP.productUomId
    );

    useCartStore.getState().clearCart();
    expect(useCartStore.getState().items).toHaveLength(0);
    expect(posSessionStorage.readCartSnapshot(USER_ID, BRANCH_DT)).toBeNull();
  });

  it('clears only the submitted cart when an old save completes after edits or switching branch', () => {
    const cart = useCartStore.getState();
    cart.setScope(USER_ID, BRANCH_DT);
    cart.addItem(AMOX_BOX);
    const submitted = useCartStore.getState().items;
    cart.updateQuantity(AMOX_BOX.productId, AMOX_BOX.productUomId, 4);
    expect(cart.clearSubmittedCart(USER_ID, BRANCH_DT, submitted)).toBe(false);
    expect(useCartStore.getState().items[0]?.quantity).toBe(4);
    const updated = useCartStore.getState().items;
    cart.setScope(USER_ID, BRANCH_NS);
    cart.addItem(AMOX_STRIP);
    expect(cart.clearSubmittedCart(USER_ID, BRANCH_DT, updated)).toBe(false);
    expect(useCartStore.getState().items).toEqual([AMOX_STRIP]);
    expect(posSessionStorage.readCartSnapshot(USER_ID, BRANCH_DT)).toBeNull();
    expect(
      posSessionStorage.readCartSnapshot(USER_ID, BRANCH_NS)?.items
    ).toEqual([AMOX_STRIP]);
  });

  it('survives a simulated page Refresh for matching userId + branchId and isolates other scopes', () => {
    useCartStore.getState().setScope(USER_ID, BRANCH_DT);
    useCartStore.getState().addItem(AMOX_BOX);

    // Simulate memory wipe on browser refresh (sessionStorage remains intact)
    useCartStore.setState({ userId: null, branchId: null, items: [] });

    expect(
      useCartStore.getState().hydrateFromSession(OTHER_USER_ID, BRANCH_DT)
    ).toBe(false);
    expect(useCartStore.getState().items).toHaveLength(0);

    expect(useCartStore.getState().hydrateFromSession(USER_ID, BRANCH_NS)).toBe(
      false
    );
    expect(useCartStore.getState().items).toHaveLength(0);

    expect(useCartStore.getState().hydrateFromSession(USER_ID, BRANCH_DT)).toBe(
      true
    );
    expect(useCartStore.getState().items).toEqual([AMOX_BOX]);
  });

  it('calculates UI preview totals without storing derived state in Zustand', () => {
    const emptyPreview = calculateCartPreview([]);
    expect(emptyPreview).toEqual({
      lineCount: 0,
      totalQuantity: 0,
      estimatedSubtotal: 0,
      hasUnavailablePrices: false,
    });

    const pricedPreview = calculateCartPreview([AMOX_BOX, AMOX_STRIP]);
    expect(pricedPreview).toEqual({
      lineCount: 2,
      totalQuantity: 3,
      estimatedSubtotal: 106.25,
      hasUnavailablePrices: false,
    });

    const unavailablePreview = calculateCartPreview([
      AMOX_BOX,
      { ...AMOX_STRIP, unitPrice: null },
    ]);
    expect(unavailablePreview).toEqual({
      lineCount: 2,
      totalQuantity: 3,
      estimatedSubtotal: null,
      hasUnavailablePrices: true,
    });
  });

  it('replaces items atomically and merges quantities on replaceItemUom', () => {
    const cart = useCartStore.getState();
    cart.setScope(USER_ID, BRANCH_DT);
    expect(cart.replaceItems(USER_ID, BRANCH_DT, [AMOX_BOX, AMOX_STRIP])).toBe(
      true
    );
    expect(useCartStore.getState().items).toHaveLength(2);

    // Switching AMOX_STRIP to AMOX_BOX merges quantities into one row
    expect(
      cart.replaceItemUom(
        USER_ID,
        BRANCH_DT,
        AMOX_STRIP.productId,
        AMOX_STRIP.productUomId,
        { ...AMOX_BOX, quantity: AMOX_STRIP.quantity }
      )
    ).toBe(true);
    expect(useCartStore.getState().items).toHaveLength(1);
    expect(useCartStore.getState().items[0]?.quantity).toBe(3);
  });

  it('calculates per-line tax and grand total in calculateCartPreviewTotals', () => {
    expect(
      calculateCartPreviewTotals([
        { ...AMOX_BOX, quantity: 1, unitPrice: 100, taxRate: 0.14 },
        { ...AMOX_STRIP, quantity: 2, unitPrice: 25, taxRate: 0 },
      ])
    ).toEqual({
      lineCount: 2,
      totalQuantity: 3,
      subtotal: 150,
      taxTotal: 14,
      grandTotal: 164,
      hasUnavailablePrices: false,
    });
  });
});
