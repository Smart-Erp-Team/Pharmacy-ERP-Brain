/** @vitest-environment jsdom */
import { beforeEach, describe, expect, it } from 'vitest';
import {
  clearAllPosSessionStorage,
  clearCartSnapshot,
  clearPendingAttempt,
  getOrCreatePendingAttempt,
  getPendingAttempt,
  posSessionStorage,
  readCartSnapshot,
  setPendingAttempt,
  writeCartSnapshot,
  type PosCartItemSnapshot,
} from './posSessionStorage';

const USER_A = '11111111-4444-4111-8111-000000000001';
const USER_B = '11111111-4444-4111-8111-000000000002';
const BRANCH_DT = '11111111-2222-4111-8111-000000000001';
const BRANCH_NS = '11111111-2222-4111-8111-000000000002';

const SAMPLE_ITEM: PosCartItemSnapshot = {
  productId: '22222222-1111-4111-8111-000000000001',
  productUomId: '33333333-1111-4111-8111-000000000001',
  productName: 'Amoxicillin 500mg',
  uomName: 'Box',
  sku: 'AMX-500',
  quantity: 2,
  unitPrice: 45.5,
};

beforeEach(() => {
  window.sessionStorage.clear();
  clearAllPosSessionStorage();
});

describe('posSessionStorage — cart snapshots', () => {
  it('persists and reads cart snapshots isolated by userId + branchId', () => {
    const written = writeCartSnapshot(USER_A, BRANCH_DT, [SAMPLE_ITEM]);
    expect(written.userId).toBe(USER_A);
    expect(written.branchId).toBe(BRANCH_DT);
    expect(written.items).toEqual([SAMPLE_ITEM]);

    const restored = readCartSnapshot(USER_A, BRANCH_DT);
    expect(restored?.items).toEqual([SAMPLE_ITEM]);
    expect(readCartSnapshot(USER_B, BRANCH_DT)).toBeNull();
    expect(readCartSnapshot(USER_A, BRANCH_NS)).toBeNull();
  });

  it('clears the snapshot when writing an empty items array or calling clearCartSnapshot', () => {
    writeCartSnapshot(USER_A, BRANCH_DT, [SAMPLE_ITEM]);
    expect(readCartSnapshot(USER_A, BRANCH_DT)).not.toBeNull();

    writeCartSnapshot(USER_A, BRANCH_DT, []);
    expect(readCartSnapshot(USER_A, BRANCH_DT)).toBeNull();

    writeCartSnapshot(USER_A, BRANCH_DT, [SAMPLE_ITEM]);
    clearCartSnapshot(USER_A, BRANCH_DT);
    expect(readCartSnapshot(USER_A, BRANCH_DT)).toBeNull();
  });

  it('discards corrupted JSON or invalid item payloads safely', () => {
    const key = `erp_pos_cart_v1:${encodeURIComponent(USER_A)}:${encodeURIComponent(BRANCH_DT)}`;
    window.sessionStorage.setItem(key, '{bad json');
    expect(readCartSnapshot(USER_A, BRANCH_DT)).toBeNull();
    expect(window.sessionStorage.getItem(key)).toBeNull();

    window.sessionStorage.setItem(
      key,
      JSON.stringify({
        userId: USER_A,
        branchId: BRANCH_DT,
        updatedAt: '2026-12-01T00:00:00.000Z',
        items: [{ ...SAMPLE_ITEM, quantity: -5 }],
      })
    );
    expect(readCartSnapshot(USER_A, BRANCH_DT)).toBeNull();
  });
});

describe('posSessionStorage — pending Idempotency-Key attempts', () => {
  it('stores, matches, and rotates pending attempts by branchId + operation + entityId + signature', () => {
    const scope = {
      branchId: BRANCH_DT,
      operation: 'sales.order.complete',
      entityId: 'ord-001',
      signature: 'cash:100.00',
    };

    const stored = setPendingAttempt(scope, 'idem-key-1234567890');
    expect(stored.idempotencyKey).toBe('idem-key-1234567890');
    expect(stored.signature).toBe('cash:100.00');

    // Exact match returns stored attempt
    expect(getPendingAttempt(scope)?.idempotencyKey).toBe(
      'idem-key-1234567890'
    );

    // Different payload signature must NOT reuse old key (prevents 409 IDEMPOTENCY_MISMATCH)
    expect(
      getPendingAttempt({ ...scope, signature: 'cash:150.00' })
    ).toBeNull();

    // Different branch or entity is isolated
    expect(getPendingAttempt({ ...scope, branchId: BRANCH_NS })).toBeNull();
    expect(getPendingAttempt({ ...scope, entityId: 'ord-002' })).toBeNull();

    // Clearing removes the attempt
    clearPendingAttempt({
      branchId: BRANCH_DT,
      operation: 'sales.order.complete',
      entityId: 'ord-001',
    });
    expect(getPendingAttempt(scope)).toBeNull();
  });

  it('reuses key on matching signature and rotates on changed signature via getOrCreatePendingAttempt', () => {
    let counter = 0;
    const nextKey = () => `generated-key-00000000-${++counter}`;

    const first = getOrCreatePendingAttempt(
      {
        branchId: BRANCH_DT,
        operation: 'sales.order.create',
        signature: 'sig-v1',
      },
      nextKey
    );
    const second = getOrCreatePendingAttempt(
      {
        branchId: BRANCH_DT,
        operation: 'sales.order.create',
        signature: 'sig-v1',
      },
      nextKey
    );
    expect(second.idempotencyKey).toBe(first.idempotencyKey);

    const third = getOrCreatePendingAttempt(
      {
        branchId: BRANCH_DT,
        operation: 'sales.order.create',
        signature: 'sig-v2',
      },
      nextKey
    );
    expect(third.idempotencyKey).not.toBe(first.idempotencyKey);
    expect(third.signature).toBe('sig-v2');
  });

  it('rejects empty or overlong Idempotency-Key values', () => {
    const scope = {
      branchId: BRANCH_DT,
      operation: 'sales.return.create',
      signature: 'ret-1',
    };
    expect(() => setPendingAttempt(scope, '   ')).toThrow();
    expect(() => setPendingAttempt(scope, 'x'.repeat(101))).toThrow();
  });
});

describe('posSessionStorage — clearAllPosSessionStorage', () => {
  it('wipes all cart snapshots and pending attempts without touching auth token keys', () => {
    window.sessionStorage.setItem('erp_access_token', 'keep-this-token');
    window.sessionStorage.setItem('erp_refresh_token', 'keep-this-refresh');
    window.sessionStorage.setItem('erp_organization_code', 'MEDCARE');

    posSessionStorage.writeCartSnapshot(USER_A, BRANCH_DT, [SAMPLE_ITEM]);
    posSessionStorage.writeCartSnapshot(USER_B, BRANCH_NS, [SAMPLE_ITEM]);
    posSessionStorage.setPendingAttempt(
      {
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-1',
        signature: 'sig-1',
      },
      'idem-key-1234567890'
    );

    posSessionStorage.clearAllPosSessionStorage();

    expect(readCartSnapshot(USER_A, BRANCH_DT)).toBeNull();
    expect(readCartSnapshot(USER_B, BRANCH_NS)).toBeNull();
    expect(
      getPendingAttempt({
        branchId: BRANCH_DT,
        operation: 'sales.order.complete',
        entityId: 'ord-1',
        signature: 'sig-1',
      })
    ).toBeNull();

    expect(window.sessionStorage.getItem('erp_access_token')).toBe(
      'keep-this-token'
    );
    expect(window.sessionStorage.getItem('erp_refresh_token')).toBe(
      'keep-this-refresh'
    );
    expect(window.sessionStorage.getItem('erp_organization_code')).toBe(
      'MEDCARE'
    );
  });

  it('isolates pending Idempotency-Key attempts across different session owners and organizations', () => {
    const scope = {
      branchId: BRANCH_DT,
      operation: 'sales.order.complete',
      entityId: 'ord-owner-1',
      signature: 'cash:50.00',
    };

    posSessionStorage.setSessionOwner(USER_A, 'org-1');
    setPendingAttempt(scope, 'idem-user-a-key-1234');
    expect(getPendingAttempt(scope)?.idempotencyKey).toBe(
      'idem-user-a-key-1234'
    );

    // Switching to User B in the same org must not expose User A's attempt.
    posSessionStorage.setSessionOwner(USER_B, 'org-1');
    expect(getPendingAttempt(scope)).toBeNull();

    // Switching to User A in a different org must not expose org-1's attempt.
    posSessionStorage.setSessionOwner(USER_A, 'org-2');
    expect(getPendingAttempt(scope)).toBeNull();

    // Switching back to original owner restores the scoped attempt.
    posSessionStorage.setSessionOwner(USER_A, 'org-1');
    expect(getPendingAttempt(scope)?.idempotencyKey).toBe(
      'idem-user-a-key-1234'
    );
  });

  it('preserves owner-scoped settle-refund attempts when clearAllPosSessionStorage({ preserveRefunds: true }) runs', () => {
    posSessionStorage.setSessionOwner(USER_A, 'org-1');
    const refundScope = {
      branchId: BRANCH_DT,
      operation: 'sales-returns:settle-refund',
      entityId: 'ret-preserve-1',
      signature: 'refund:25.00',
    };
    const checkoutScope = {
      branchId: BRANCH_DT,
      operation: 'sales.order.complete',
      entityId: 'ord-clear-1',
      signature: 'cash:25.00',
    };

    setPendingAttempt(refundScope, 'idem-refund-preserve');
    setPendingAttempt(checkoutScope, 'idem-checkout-clear');

    clearAllPosSessionStorage({ preserveRefunds: true });

    expect(getPendingAttempt(refundScope)?.idempotencyKey).toBe(
      'idem-refund-preserve'
    );
    expect(getPendingAttempt(checkoutScope)).toBeNull();
  });

  it('uses the in-memory overlay authoritatively when sessionStorage.setItem throws QuotaExceededError', () => {
    const scope = {
      branchId: BRANCH_DT,
      operation: 'sales.order.complete',
      entityId: 'ord-quota-1',
      signature: 'v1',
    };
    setPendingAttempt(scope, 'idem-stale-key-0001');

    const originalSetItem = Storage.prototype.setItem;
    Storage.prototype.setItem = function () {
      throw new DOMException('Quota exceeded', 'QuotaExceededError');
    };
    try {
      setPendingAttempt(
        { ...scope, signature: 'v2' },
        'idem-fresh-overlay-0002'
      );
      expect(
        getPendingAttempt({ ...scope, signature: 'v2' })?.idempotencyKey
      ).toBe('idem-fresh-overlay-0002');
      expect(getPendingAttempt({ ...scope, signature: 'v1' })).toBeNull();
    } finally {
      Storage.prototype.setItem = originalSetItem;
    }
  });
});
