/**
 * Pharmacy ERP — POS Cart Store (Zustand v5)
 *
 * Second authorized client-state store (`skill: client-state`, `STRUCTURE.md`:
 * `stores/cartStore.ts`). Holds ONLY unsaved local POS cart rows and their
 * `(userId, branchId)` scope.
 *
 * Strict invariants:
 * - Zero server data and zero API calls inside this store.
 * - Zero derived totals stored in state; compute display previews via
 *   `calculateCartPreview(items)` (authoritative prices/tax come from the API).
 * - Synced exclusively through `lib/api/posSessionStorage.ts` so an unsaved
 *   cart survives page Refresh for the same `(userId, branchId)` and is wiped
 *   on logout, session reset, or branch change.
 */

import { create } from 'zustand';
import {
  posSessionStorage,
  type PosCartItemSnapshot,
} from '../lib/api/posSessionStorage';
import type { Uuid } from '../types/api';

export type CartItem = PosCartItemSnapshot;

export interface CartPreview {
  readonly lineCount: number;
  readonly totalQuantity: number;
  /**
   * UI display preview only; `null` when any cart item lacks a unit price
   * (`DESIGN.md §8`: never convert unavailable values to `0`).
   * Authoritative pricing and tax are always computed by the backend.
   */
  readonly estimatedSubtotal: number | null;
  readonly hasUnavailablePrices: boolean;
}

export interface CartPreviewTotals {
  readonly lineCount: number;
  readonly totalQuantity: number;
  readonly subtotal: number | null;
  readonly taxTotal: number | null;
  readonly grandTotal: number | null;
  readonly hasUnavailablePrices: boolean;
}

export interface CartState {
  readonly userId: Uuid | null;
  readonly branchId: Uuid | null;
  readonly items: readonly CartItem[];
  setScope: (userId: Uuid | null, branchId: Uuid | null) => void;
  addItem: (item: CartItem) => boolean;
  updateQuantity: (
    productId: Uuid,
    productUomId: Uuid,
    quantity: number
  ) => boolean;
  replaceItems: (
    userId: Uuid,
    branchId: Uuid,
    nextItems: readonly CartItem[]
  ) => boolean;
  replaceItemUom: (
    userId: Uuid,
    branchId: Uuid,
    productId: Uuid,
    oldUomId: Uuid,
    newItem: CartItem
  ) => boolean;
  removeItem: (productId: Uuid, productUomId: Uuid) => void;
  hydrateFromSession: (userId: Uuid, branchId: Uuid) => boolean;
  clearCart: () => void;
  clearSubmittedCart: (
    userId: Uuid,
    branchId: Uuid,
    submitted: readonly CartItem[]
  ) => boolean;
}

function normalizeScopeId(id: Uuid | null): Uuid | null {
  if (id === null) {
    return null;
  }
  const trimmed = id.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function isValidPositiveQuantity(quantity: number): boolean {
  return (
    typeof quantity === 'number' && Number.isFinite(quantity) && quantity > 0
  );
}

function roundQuantity4(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 1e4) / 1e4;
  return Object.is(rounded, -0) ? 0 : rounded;
}

function roundMoney2(value: number): number {
  const rounded = Math.round((value + Number.EPSILON) * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
}

function isValidUnitPrice(unitPrice: number | null): boolean {
  return (
    unitPrice === null ||
    (typeof unitPrice === 'number' &&
      Number.isFinite(unitPrice) &&
      unitPrice >= 0)
  );
}

function isSameCartLine(
  item: CartItem,
  productId: Uuid,
  productUomId: Uuid
): boolean {
  return item.productId === productId && item.productUomId === productUomId;
}

const PERSIST_DEBOUNCE_MS = 150;
let pendingPersistTimer: ReturnType<typeof setTimeout> | null = null;
let pendingPersistPayload: {
  userId: Uuid;
  branchId: Uuid;
  items: readonly CartItem[];
} | null = null;

function cancelPendingPersist(): void {
  if (pendingPersistTimer !== null) {
    clearTimeout(pendingPersistTimer);
    pendingPersistTimer = null;
  }
  pendingPersistPayload = null;
}

export function flushCartPersistence(): void {
  if (pendingPersistTimer !== null) {
    clearTimeout(pendingPersistTimer);
    pendingPersistTimer = null;
  }
  if (pendingPersistPayload) {
    const { userId, branchId, items } = pendingPersistPayload;
    pendingPersistPayload = null;
    posSessionStorage.writeCartSnapshot(userId, branchId, items);
  }
}

function persistIfScoped(
  userId: Uuid | null,
  branchId: Uuid | null,
  items: readonly CartItem[]
): void {
  cancelPendingPersist();
  if (userId && branchId) {
    posSessionStorage.writeCartSnapshot(userId, branchId, items);
  }
}

function persistDebouncedIfScoped(
  userId: Uuid | null,
  branchId: Uuid | null,
  items: readonly CartItem[]
): void {
  if (!userId || !branchId) {
    return;
  }
  pendingPersistPayload = { userId, branchId, items };
  if (pendingPersistTimer !== null) {
    clearTimeout(pendingPersistTimer);
  }
  pendingPersistTimer = setTimeout(() => {
    flushCartPersistence();
  }, PERSIST_DEBOUNCE_MS);
}

/**
 * Pure helper to compute UI-only preview counts and estimated subtotal from
 * cart items. Never stored in Zustand state and never submitted to the backend.
 * Uses per-line cent rounding to stay aligned with `PosCartLineRow`.
 */
export function calculateCartPreview(items: readonly CartItem[]): CartPreview {
  let totalQuantity = 0;
  let subtotal = 0;
  let hasUnavailablePrices = false;

  for (const item of items) {
    totalQuantity = roundQuantity4(totalQuantity + item.quantity);
    if (item.unitPrice === null) {
      hasUnavailablePrices = true;
    } else {
      subtotal += roundMoney2(item.quantity * item.unitPrice);
    }
  }

  return {
    lineCount: items.length,
    totalQuantity,
    estimatedSubtotal: hasUnavailablePrices ? null : roundMoney2(subtotal),
    hasUnavailablePrices,
  };
}

/**
 * Pure helper computing display preview subtotal, per-line tax, and grand total
 * using `item.taxRate ?? 0` so VAT-taxed items align with backend totals.
 */
export function calculateCartPreviewTotals(
  items: readonly CartItem[]
): CartPreviewTotals {
  let totalQuantity = 0;
  let subtotal = 0;
  let taxTotal = 0;
  let hasUnavailablePrices = false;

  for (const item of items) {
    totalQuantity = roundQuantity4(totalQuantity + item.quantity);
    if (item.unitPrice === null) {
      hasUnavailablePrices = true;
    } else {
      const lineSub = roundMoney2(item.quantity * item.unitPrice);
      const rate =
        typeof item.taxRate === 'number' && Number.isFinite(item.taxRate)
          ? item.taxRate
          : 0;
      const lineTax = roundMoney2(lineSub * rate);
      subtotal += lineSub;
      taxTotal += lineTax;
    }
  }

  const roundedSubtotal = hasUnavailablePrices ? null : roundMoney2(subtotal);
  const roundedTax = hasUnavailablePrices ? null : roundMoney2(taxTotal);

  return {
    lineCount: items.length,
    totalQuantity,
    subtotal: roundedSubtotal,
    taxTotal: roundedTax,
    grandTotal:
      roundedSubtotal !== null && roundedTax !== null
        ? roundMoney2(roundedSubtotal + roundedTax)
        : null,
    hasUnavailablePrices,
  };
}

function normalizeCartItem(item: CartItem): CartItem | null {
  if (
    item.productId.trim().length === 0 ||
    item.productUomId.trim().length === 0 ||
    !isValidPositiveQuantity(item.quantity) ||
    !isValidUnitPrice(item.unitPrice)
  ) {
    return null;
  }
  return {
    productId: item.productId,
    productUomId: item.productUomId,
    productName: item.productName,
    uomName: item.uomName,
    sku: item.sku,
    quantity: roundQuantity4(item.quantity),
    unitPrice: item.unitPrice,
    ...(typeof item.taxRate === 'number' ? { taxRate: item.taxRate } : {}),
  };
}

export const useCartStore = create<CartState>()((set, get) => ({
  userId: null,
  branchId: null,
  items: [],

  setScope: (rawUserId: Uuid | null, rawBranchId: Uuid | null) => {
    const userId = normalizeScopeId(rawUserId);
    const branchId = normalizeScopeId(rawBranchId);
    const current = get();

    if (current.userId === userId && current.branchId === branchId) {
      return;
    }
    flushCartPersistence();

    if (userId && branchId) {
      const snapshot = posSessionStorage.readCartSnapshot(userId, branchId);
      set({
        userId,
        branchId,
        items: snapshot ? [...snapshot.items] : [],
      });
      return;
    }

    set({
      userId,
      branchId,
      items: [],
    });
  },

  addItem: (item: CartItem): boolean => {
    if (
      item.productId.trim().length === 0 ||
      item.productUomId.trim().length === 0 ||
      !isValidPositiveQuantity(item.quantity) ||
      !isValidUnitPrice(item.unitPrice)
    ) {
      return false;
    }

    const { userId, branchId, items } = get();
    const existingIndex = items.findIndex((candidate) =>
      isSameCartLine(candidate, item.productId, item.productUomId)
    );

    const nextItems: readonly CartItem[] =
      existingIndex >= 0
        ? items.map((candidate, index) =>
            index === existingIndex
              ? {
                  ...candidate,
                  productName: item.productName,
                  uomName: item.uomName,
                  sku: item.sku,
                  unitPrice: item.unitPrice,
                  ...(typeof item.taxRate === 'number'
                    ? { taxRate: item.taxRate }
                    : {}),
                  quantity: roundQuantity4(candidate.quantity + item.quantity),
                }
              : candidate
          )
        : [
            ...items,
            {
              productId: item.productId,
              productUomId: item.productUomId,
              productName: item.productName,
              uomName: item.uomName,
              sku: item.sku,
              quantity: item.quantity,
              unitPrice: item.unitPrice,
              ...(typeof item.taxRate === 'number'
                ? { taxRate: item.taxRate }
                : {}),
            },
          ];

    set({ items: nextItems });
    persistIfScoped(userId, branchId, nextItems);
    return true;
  },

  updateQuantity: (
    productId: Uuid,
    productUomId: Uuid,
    quantity: number
  ): boolean => {
    if (!isValidPositiveQuantity(quantity)) {
      return false;
    }

    const { userId, branchId, items } = get();
    const exists = items.some((candidate) =>
      isSameCartLine(candidate, productId, productUomId)
    );
    if (!exists) {
      return false;
    }

    const nextItems: readonly CartItem[] = items.map((candidate) =>
      isSameCartLine(candidate, productId, productUomId)
        ? { ...candidate, quantity }
        : candidate
    );

    set({ items: nextItems });
    persistDebouncedIfScoped(userId, branchId, nextItems);
    return true;
  },

  replaceItems: (
    rawUserId: Uuid,
    rawBranchId: Uuid,
    nextItems: readonly CartItem[]
  ): boolean => {
    const userId = normalizeScopeId(rawUserId);
    const branchId = normalizeScopeId(rawBranchId);
    if (!userId || !branchId) {
      return false;
    }
    const merged: CartItem[] = [];
    for (const candidate of nextItems) {
      const normalized = normalizeCartItem(candidate);
      if (!normalized) {
        return false;
      }
      const existingIndex = merged.findIndex((entry) =>
        isSameCartLine(entry, normalized.productId, normalized.productUomId)
      );
      if (existingIndex >= 0) {
        const existing = merged[existingIndex];
        merged[existingIndex] = {
          ...existing,
          ...normalized,
          quantity: roundQuantity4(existing.quantity + normalized.quantity),
        };
      } else {
        merged.push(normalized);
      }
    }
    set({ userId, branchId, items: merged });
    persistIfScoped(userId, branchId, merged);
    return true;
  },

  replaceItemUom: (
    rawUserId: Uuid,
    rawBranchId: Uuid,
    productId: Uuid,
    oldUomId: Uuid,
    newItem: CartItem
  ): boolean => {
    const userId = normalizeScopeId(rawUserId);
    const branchId = normalizeScopeId(rawBranchId);
    const normalized = normalizeCartItem(newItem);
    if (!userId || !branchId || !normalized) {
      return false;
    }
    const current = get();
    if (current.userId !== userId || current.branchId !== branchId) {
      return false;
    }
    const oldIndex = current.items.findIndex((entry) =>
      isSameCartLine(entry, productId, oldUomId)
    );
    if (oldIndex < 0) {
      return false;
    }
    if (oldUomId === normalized.productUomId) {
      const nextItems = current.items.map((entry, idx) =>
        idx === oldIndex ? normalized : entry
      );
      set({ items: nextItems });
      persistIfScoped(userId, branchId, nextItems);
      return true;
    }
    const targetIndex = current.items.findIndex((entry) =>
      isSameCartLine(entry, normalized.productId, normalized.productUomId)
    );
    const nextItems: CartItem[] = [];
    current.items.forEach((entry, idx) => {
      if (idx === oldIndex) {
        if (targetIndex < 0) {
          nextItems.push(normalized);
        }
        return;
      }
      if (idx === targetIndex) {
        nextItems.push({
          ...entry,
          ...normalized,
          quantity: roundQuantity4(entry.quantity + normalized.quantity),
        });
        return;
      }
      nextItems.push(entry);
    });
    set({ items: nextItems });
    persistIfScoped(userId, branchId, nextItems);
    return true;
  },

  removeItem: (productId: Uuid, productUomId: Uuid) => {
    const { userId, branchId, items } = get();
    const nextItems = items.filter(
      (candidate) => !isSameCartLine(candidate, productId, productUomId)
    );

    if (nextItems.length === items.length) {
      return;
    }

    set({ items: nextItems });
    persistIfScoped(userId, branchId, nextItems);
  },

  hydrateFromSession: (rawUserId: Uuid, rawBranchId: Uuid): boolean => {
    flushCartPersistence();
    const userId = normalizeScopeId(rawUserId);
    const branchId = normalizeScopeId(rawBranchId);
    if (!userId || !branchId) {
      set({ userId: null, branchId: null, items: [] });
      return false;
    }

    const snapshot = posSessionStorage.readCartSnapshot(userId, branchId);
    if (snapshot) {
      set({
        userId,
        branchId,
        items: [...snapshot.items],
      });
      return true;
    }

    set({
      userId,
      branchId,
      items: [],
    });
    return false;
  },

  clearSubmittedCart: (userId, branchId, submitted) => {
    flushCartPersistence();
    const current = get();
    const active = current.userId === userId && current.branchId === branchId;
    const items = active
      ? current.items
      : posSessionStorage.readCartSnapshot(userId, branchId)?.items;
    const matches =
      items?.length === submitted.length &&
      items.every((line, index) => {
        const saved = submitted[index];
        return (
          saved &&
          isSameCartLine(line, saved.productId, saved.productUomId) &&
          line.quantity === saved.quantity
        );
      });
    if (!matches) return false;
    posSessionStorage.clearCartSnapshot(userId, branchId);
    if (active) set({ items: [] });
    return active;
  },

  clearCart: () => {
    cancelPendingPersist();
    const { userId, branchId } = get();
    if (userId && branchId) {
      posSessionStorage.clearCartSnapshot(userId, branchId);
    }
    set({ items: [] });
  },
}));
