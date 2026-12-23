/**
 * Pharmacy ERP — POS Session Storage (Stage 2)
 *
 * Dedicated `sessionStorage` module (with in-memory fallback for Node/SSR/test
 * environments) for two short-lived POS client artifacts:
 * 1. Unsaved POS cart snapshots scoped by `userId` + `branchId`
 * 2. Pending `Idempotency-Key` mutation attempts scoped by `branchId` +
 *    `operation` + `entityId` / payload `signature`
 *
 * Architectural boundaries:
 * - Auth tokens remain exclusively in `lib/auth/tokenStorage.ts`.
 * - Server data stays in TanStack Query; this module holds local draft/attempt
 *   recovery state only. A branch selection retains scoped pending refunds.
 *   Logout, session reset and node changes clear all POS data.
 */

import type { Uuid } from '../../types/api';
import {
  IDEMPOTENCY_KEY_MAX_LENGTH,
  createIdempotencyKey,
} from './idempotency';

const CART_KEY_PREFIX = 'erp_pos_cart_v1:';
const ATTEMPT_KEY_PREFIX = 'erp_pos_idempotency_v1:';
const ACTIVE_DRAFT_KEY_PREFIX = 'erp_pos_active_draft_v1:';
const POS_OWNER_KEY = 'erp_pos_owner_v1';
const UNSCOPED_OWNER_SEGMENT = '_unscoped_';
const ATTEMPT_OPERATION_SEGMENT_INDEX = 3;
export const SETTLE_REFUND_OPERATION = 'sales-returns:settle-refund';
export class RefundStorageError extends Error {
  constructor(
    message = 'Cannot save the refund attempt. Check browser storage before retrying.'
  ) {
    super(message);
  }
}
const ROOT_ENTITY_SEGMENT = '_root_';

export interface PosCartItemSnapshot {
  readonly productId: Uuid;
  readonly productUomId: Uuid;
  readonly productName: string;
  readonly uomName: string;
  readonly sku: string;
  readonly quantity: number;
  readonly unitPrice: number | null;
  readonly taxRate?: number;
}

export interface PosCartSnapshot {
  readonly userId: Uuid;
  readonly branchId: Uuid;
  readonly items: readonly PosCartItemSnapshot[];
  readonly updatedAt: string;
}

export interface PosPendingAttemptScope {
  readonly branchId: Uuid;
  readonly operation: string;
  readonly entityId?: string | null;
  readonly signature?: string;
  readonly userId?: Uuid | null;
  readonly organizationId?: Uuid | null;
}

export interface PosPendingAttemptRecord {
  readonly idempotencyKey: string;
  readonly signature: string;
  readonly branchId: Uuid;
  readonly operation: string;
  readonly entityId: string | null;
  readonly ownerKey?: string;
  readonly createdAt: string;
}

export interface PosActiveDraftRecord {
  readonly orderId: Uuid;
  readonly branchId: Uuid;
  readonly signature: string;
  readonly updatedAt: string;
}

interface StorageLike {
  getItem: (key: string) => string | null;
  setItem: (key: string, value: string) => void;
  removeItem: (key: string) => void;
  listKeys: () => string[];
}

// Authoritative write-failure overlay (`null` shadows failed browser removals).
const inMemoryStore = new Map<string, string | null>();

const memoryStorage: StorageLike = {
  getItem: (key: string) => inMemoryStore.get(key) ?? null,
  setItem: (key: string, value: string) => {
    inMemoryStore.set(key, value);
  },
  removeItem: (key: string) => {
    inMemoryStore.delete(key);
  },
  listKeys: () => Array.from(inMemoryStore.keys()),
};

function getStorage(): StorageLike {
  if (
    typeof window !== 'undefined' &&
    typeof window.sessionStorage !== 'undefined'
  ) {
    const browserStorage = window.sessionStorage;
    return {
      getItem: (key: string) => browserStorage.getItem(key),
      setItem: (key: string, value: string) =>
        browserStorage.setItem(key, value),
      removeItem: (key: string) => browserStorage.removeItem(key),
      listKeys: () => {
        const keys: string[] = [];
        for (let index = 0; index < browserStorage.length; index += 1) {
          const key = browserStorage.key(index);
          if (key !== null) {
            keys.push(key);
          }
        }
        return keys;
      },
    };
  }
  return memoryStorage;
}

function readRaw(key: string): string | null {
  if (inMemoryStore.has(key)) {
    return inMemoryStore.get(key) ?? null;
  }
  try {
    return getStorage().getItem(key);
  } catch {
    return null;
  }
}

function writeRaw(key: string, value: string): void {
  const storage = getStorage();
  if (storage === memoryStorage) {
    inMemoryStore.set(key, value);
    return;
  }
  try {
    storage.setItem(key, value);
    inMemoryStore.delete(key);
  } catch (error: unknown) {
    console.warn('Unable to persist POS session entry to storage', error);
    inMemoryStore.set(key, value);
  }
}

function removeRaw(key: string): void {
  const storage = getStorage();
  if (storage === memoryStorage) {
    inMemoryStore.delete(key);
    return;
  }
  try {
    storage.removeItem(key);
    inMemoryStore.delete(key);
  } catch (error: unknown) {
    console.warn('Unable to remove POS session entry from storage', error);
    inMemoryStore.set(key, null);
  }
}

function isPlainRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0;
}

function isValidCartItem(value: unknown): value is PosCartItemSnapshot {
  if (!isPlainRecord(value)) {
    return false;
  }

  const validUnitPrice =
    value.unitPrice === null ||
    (typeof value.unitPrice === 'number' &&
      Number.isFinite(value.unitPrice) &&
      value.unitPrice >= 0);

  const validTaxRate =
    value.taxRate === undefined ||
    (typeof value.taxRate === 'number' &&
      Number.isFinite(value.taxRate) &&
      value.taxRate >= 0);

  return (
    isNonEmptyString(value.productId) &&
    isNonEmptyString(value.productUomId) &&
    typeof value.productName === 'string' &&
    typeof value.uomName === 'string' &&
    typeof value.sku === 'string' &&
    typeof value.quantity === 'number' &&
    Number.isFinite(value.quantity) &&
    value.quantity > 0 &&
    validUnitPrice &&
    validTaxRate
  );
}

function buildOwnerKey(
  userId?: string | null,
  organizationId?: string | null
): string | null {
  const trimmedUserId = userId?.trim() ?? '';
  if (!trimmedUserId) {
    return null;
  }
  const trimmedOrgId = organizationId?.trim() ?? '';
  return trimmedOrgId ? `${trimmedOrgId}:${trimmedUserId}` : trimmedUserId;
}

export function getSessionOwner(): string | null {
  const raw = readRaw(POS_OWNER_KEY);
  return raw && raw.trim().length > 0 ? raw.trim() : null;
}

export function setSessionOwner(
  userId: Uuid | null,
  organizationId?: Uuid | null
): void {
  const ownerKey = buildOwnerKey(userId, organizationId);
  if (!ownerKey) {
    removeRaw(POS_OWNER_KEY);
    return;
  }
  writeRaw(POS_OWNER_KEY, ownerKey);
}

function resolveOwnerSegment(
  userId?: Uuid | null,
  organizationId?: Uuid | null
): string {
  const explicitOwner = buildOwnerKey(userId, organizationId);
  const ownerKey = explicitOwner ?? getSessionOwner();
  return ownerKey ? encodeURIComponent(ownerKey) : UNSCOPED_OWNER_SEGMENT;
}

function buildCartStorageKey(userId: Uuid, branchId: Uuid): string {
  return `${CART_KEY_PREFIX}${encodeURIComponent(userId.trim())}:${encodeURIComponent(branchId.trim())}`;
}

function buildAttemptStorageKey(
  branchId: Uuid,
  operation: string,
  entityId?: string | null,
  userId?: Uuid | null,
  organizationId?: Uuid | null
): string {
  const normalizedEntity =
    entityId && entityId.trim().length > 0
      ? entityId.trim()
      : ROOT_ENTITY_SEGMENT;
  const ownerSegment = resolveOwnerSegment(userId, organizationId);
  return `${ATTEMPT_KEY_PREFIX}${ownerSegment}:${encodeURIComponent(branchId.trim())}:${encodeURIComponent(operation.trim())}:${encodeURIComponent(normalizedEntity)}`;
}

function isPosSessionKey(key: string): boolean {
  return (
    key === POS_OWNER_KEY ||
    key.startsWith(CART_KEY_PREFIX) ||
    key.startsWith(ATTEMPT_KEY_PREFIX) ||
    key.startsWith(ACTIVE_DRAFT_KEY_PREFIX)
  );
}

function buildActiveDraftStorageKey(
  branchId: Uuid,
  userId?: Uuid | null,
  organizationId?: Uuid | null
): string {
  const ownerSegment = resolveOwnerSegment(userId, organizationId);
  return `${ACTIVE_DRAFT_KEY_PREFIX}${ownerSegment}:${encodeURIComponent(branchId.trim())}`;
}

export function readActiveDraft(
  branchId: Uuid,
  userId?: Uuid | null,
  organizationId?: Uuid | null
): PosActiveDraftRecord | null {
  const trimmedBranchId = branchId.trim();
  if (!trimmedBranchId) return null;
  const key = buildActiveDraftStorageKey(
    trimmedBranchId,
    userId,
    organizationId
  );
  const raw = readRaw(key);
  if (!raw) return null;
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    removeRaw(key);
    return null;
  }
  if (
    !isPlainRecord(parsed) ||
    !isNonEmptyString(parsed.orderId) ||
    parsed.branchId !== trimmedBranchId ||
    typeof parsed.signature !== 'string' ||
    !isNonEmptyString(parsed.updatedAt)
  ) {
    removeRaw(key);
    return null;
  }
  return {
    orderId: parsed.orderId,
    branchId: trimmedBranchId,
    signature: parsed.signature,
    updatedAt: parsed.updatedAt,
  };
}

export function writeActiveDraft(
  draft: Omit<PosActiveDraftRecord, 'updatedAt'>,
  userId?: Uuid | null,
  organizationId?: Uuid | null
): PosActiveDraftRecord | null {
  const trimmedBranchId = draft.branchId.trim();
  const trimmedOrderId = draft.orderId.trim();
  if (!trimmedBranchId || !trimmedOrderId) return null;
  const record: PosActiveDraftRecord = {
    orderId: trimmedOrderId,
    branchId: trimmedBranchId,
    signature: draft.signature,
    updatedAt: new Date().toISOString(),
  };
  writeRaw(
    buildActiveDraftStorageKey(trimmedBranchId, userId, organizationId),
    JSON.stringify(record)
  );
  return record;
}

export function clearActiveDraft(
  branchId: Uuid,
  userId?: Uuid | null,
  organizationId?: Uuid | null
): void {
  const trimmedBranchId = branchId.trim();
  if (!trimmedBranchId) return;
  removeRaw(
    buildActiveDraftStorageKey(trimmedBranchId, userId, organizationId)
  );
}

/**
 * Reads an unsaved POS cart snapshot for the exact `(userId, branchId)` pair.
 * Returns `null` if absent, malformed, or scoped to a different user/branch.
 */
export function readCartSnapshot(
  userId: Uuid,
  branchId: Uuid
): PosCartSnapshot | null {
  const trimmedUserId = userId.trim();
  const trimmedBranchId = branchId.trim();
  if (!trimmedUserId || !trimmedBranchId) {
    return null;
  }

  const key = buildCartStorageKey(trimmedUserId, trimmedBranchId);
  const raw = readRaw(key);
  if (!raw) {
    return null;
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    removeRaw(key);
    return null;
  }

  if (
    !isPlainRecord(parsed) ||
    parsed.userId !== trimmedUserId ||
    parsed.branchId !== trimmedBranchId ||
    !Array.isArray(parsed.items) ||
    !isNonEmptyString(parsed.updatedAt)
  ) {
    removeRaw(key);
    return null;
  }

  const validItems: PosCartItemSnapshot[] = [];
  for (const item of parsed.items) {
    if (!isValidCartItem(item)) {
      removeRaw(key);
      return null;
    }
    validItems.push({
      productId: item.productId,
      productUomId: item.productUomId,
      productName: item.productName,
      uomName: item.uomName,
      sku: item.sku,
      quantity: item.quantity,
      unitPrice: item.unitPrice,
      ...(typeof item.taxRate === 'number' ? { taxRate: item.taxRate } : {}),
    });
  }

  return {
    userId: trimmedUserId,
    branchId: trimmedBranchId,
    items: validItems,
    updatedAt: parsed.updatedAt,
  };
}

/**
 * Persists an unsaved POS cart snapshot for `(userId, branchId)`.
 * Writing an empty `items` array removes any previously saved snapshot.
 */
export function writeCartSnapshot(
  userId: Uuid,
  branchId: Uuid,
  items: readonly PosCartItemSnapshot[]
): PosCartSnapshot {
  const trimmedUserId = userId.trim();
  const trimmedBranchId = branchId.trim();
  const validItems = items
    .filter((item) => isValidCartItem(item))
    .map((item) => ({
      productId: item.productId,
      productUomId: item.productUomId,
      productName: item.productName,
      uomName: item.uomName,
      sku: item.sku,
      quantity: item.quantity,
      unitPrice: item.unitPrice,
      ...(typeof item.taxRate === 'number' ? { taxRate: item.taxRate } : {}),
    }));

  const snapshot: PosCartSnapshot = {
    userId: trimmedUserId,
    branchId: trimmedBranchId,
    items: validItems,
    updatedAt: new Date().toISOString(),
  };

  if (!trimmedUserId || !trimmedBranchId) {
    return snapshot;
  }

  const key = buildCartStorageKey(trimmedUserId, trimmedBranchId);
  if (validItems.length === 0) {
    removeRaw(key);
    return snapshot;
  }

  writeRaw(key, JSON.stringify(snapshot));
  return snapshot;
}

/**
 * Removes the saved POS cart snapshot for `(userId, branchId)`.
 */
export function clearCartSnapshot(userId: Uuid, branchId: Uuid): void {
  const trimmedUserId = userId.trim();
  const trimmedBranchId = branchId.trim();
  if (!trimmedUserId || !trimmedBranchId) {
    return;
  }
  removeRaw(buildCartStorageKey(trimmedUserId, trimmedBranchId));
}

/**
 * Retrieves a pending `Idempotency-Key` attempt for `(branchId, operation, entityId)`.
 * When `scope.signature` is provided, returns `null` if the stored attempt belongs
 * to a different payload signature (preventing `409 IDEMPOTENCY_MISMATCH`).
 */
export function getPendingAttempt(
  scope: PosPendingAttemptScope
): PosPendingAttemptRecord | null {
  const branchId = scope.branchId.trim();
  const operation = scope.operation.trim();
  if (!branchId || !operation) {
    return null;
  }

  const normalizedEntityId =
    scope.entityId && scope.entityId.trim().length > 0
      ? scope.entityId.trim()
      : null;

  const ownerSegment = resolveOwnerSegment(scope.userId, scope.organizationId);
  const key = buildAttemptStorageKey(
    branchId,
    operation,
    normalizedEntityId,
    scope.userId,
    scope.organizationId
  );
  const raw = readRaw(key);
  if (!raw) {
    return null;
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    if (operation !== SETTLE_REFUND_OPERATION) removeRaw(key);
    return null;
  }

  if (
    !isPlainRecord(parsed) ||
    !isNonEmptyString(parsed.idempotencyKey) ||
    parsed.idempotencyKey.length > IDEMPOTENCY_KEY_MAX_LENGTH ||
    typeof parsed.signature !== 'string' ||
    parsed.branchId !== branchId ||
    parsed.operation !== operation ||
    (parsed.entityId !== null && typeof parsed.entityId !== 'string') ||
    parsed.entityId !== normalizedEntityId ||
    (parsed.ownerKey !== undefined &&
      (typeof parsed.ownerKey !== 'string' ||
        encodeURIComponent(parsed.ownerKey) !== ownerSegment)) ||
    !isNonEmptyString(parsed.createdAt)
  ) {
    if (operation !== SETTLE_REFUND_OPERATION) removeRaw(key);
    return null;
  }

  if (scope.signature !== undefined && parsed.signature !== scope.signature) {
    return null;
  }

  return {
    idempotencyKey: parsed.idempotencyKey,
    signature: parsed.signature,
    branchId,
    operation,
    entityId: normalizedEntityId,
    ...(typeof parsed.ownerKey === 'string'
      ? { ownerKey: parsed.ownerKey }
      : {}),
    createdAt: parsed.createdAt,
  };
}

/**
 * Stores a pending `Idempotency-Key` attempt for `(branchId, operation, entityId)`
 * and its payload `signature` so retries across a refresh reuse the exact same key.
 */
export function setPendingAttempt(
  scope: PosPendingAttemptScope,
  idempotencyKey: string
): PosPendingAttemptRecord {
  const branchId = scope.branchId.trim();
  const operation = scope.operation.trim();
  const trimmedKey = idempotencyKey.trim();

  if (!branchId || !operation) {
    throw new Error(
      'Pending idempotency attempt requires non-empty branchId and operation.'
    );
  }

  if (
    trimmedKey.length === 0 ||
    trimmedKey.length > IDEMPOTENCY_KEY_MAX_LENGTH
  ) {
    throw new Error(
      `Idempotency key must be between 1 and ${IDEMPOTENCY_KEY_MAX_LENGTH} characters.`
    );
  }

  const normalizedEntityId =
    scope.entityId && scope.entityId.trim().length > 0
      ? scope.entityId.trim()
      : null;

  const ownerKey =
    buildOwnerKey(scope.userId, scope.organizationId) ??
    getSessionOwner() ??
    UNSCOPED_OWNER_SEGMENT;

  const record: PosPendingAttemptRecord = {
    idempotencyKey: trimmedKey,
    signature: scope.signature ?? '',
    branchId,
    operation,
    entityId: normalizedEntityId,
    ownerKey,
    createdAt: new Date().toISOString(),
  };

  const key = buildAttemptStorageKey(
    branchId,
    operation,
    normalizedEntityId,
    scope.userId,
    scope.organizationId
  );
  if (operation === SETTLE_REFUND_OPERATION) {
    // A volatile fallback cannot guarantee a safe replay after reload.
    try {
      const storage = getStorage();
      if (storage === memoryStorage) throw new RefundStorageError();
      const existingOverlay = inMemoryStore.has(key)
        ? inMemoryStore.get(key)
        : undefined;
      if (
        existingOverlay !== null &&
        (existingOverlay !== undefined || storage.getItem(key) !== null)
      )
        throw new RefundStorageError(
          'Verify the existing refund before retrying. The saved attempt could not be read.'
        );
      const value = JSON.stringify(record);
      storage.setItem(key, value);
      if (storage.getItem(key) !== value) throw new RefundStorageError();
      inMemoryStore.delete(key);
    } catch (error) {
      if (error instanceof RefundStorageError) throw error;
      throw new RefundStorageError();
    }
  } else writeRaw(key, JSON.stringify(record));
  return record;
}

/**
 * Clears the pending `Idempotency-Key` attempt for `(branchId, operation, entityId)`.
 */
export function clearPendingAttempt(
  scope: Omit<PosPendingAttemptScope, 'signature'>
): void {
  const branchId = scope.branchId.trim();
  const operation = scope.operation.trim();
  if (!branchId || !operation) {
    return;
  }

  const key = buildAttemptStorageKey(
    branchId,
    operation,
    scope.entityId,
    scope.userId,
    scope.organizationId
  );
  removeRaw(key);
}

/**
 * Returns the existing pending attempt when its payload `signature` matches, or
 * generates and stores a fresh `Idempotency-Key` when no attempt exists or the
 * payload signature changed.
 */
export function getOrCreatePendingAttempt(
  scope: PosPendingAttemptScope & { readonly signature: string },
  generateKey: () => string = createIdempotencyKey
): PosPendingAttemptRecord {
  const existing = getPendingAttempt(scope);
  if (existing) {
    return existing;
  }
  return setPendingAttempt(scope, generateKey());
}

/**
 * By default removes every POS cart snapshot and pending attempt managed
 * by this module. Never touches auth tokens or unrelated `sessionStorage` keys.
 */
export function clearAllPosSessionStorage({
  preserveRefunds = false,
} = {}): void {
  const shouldClear = (key: string) =>
    isPosSessionKey(key) &&
    !(preserveRefunds && key === POS_OWNER_KEY) &&
    !(
      preserveRefunds &&
      key.startsWith(ATTEMPT_KEY_PREFIX) &&
      key.split(':')[ATTEMPT_OPERATION_SEGMENT_INDEX] ===
        encodeURIComponent(SETTLE_REFUND_OPERATION)
    );

  const overlayKeysToClear = Array.from(inMemoryStore.keys()).filter(
    shouldClear
  );
  const storage = getStorage();
  if (storage === memoryStorage) {
    for (const key of overlayKeysToClear) {
      inMemoryStore.delete(key);
    }
    return;
  }

  try {
    const keysToRemove = Array.from(
      new Set([
        ...storage.listKeys().filter(shouldClear),
        ...overlayKeysToClear,
      ])
    );
    for (const key of keysToRemove) {
      try {
        storage.removeItem(key);
        inMemoryStore.delete(key);
      } catch (error: unknown) {
        console.warn('Unable to clear POS session entry from storage', error);
        inMemoryStore.set(key, null);
      }
    }
  } catch (error: unknown) {
    console.warn('Unable to clear POS session entries from storage', error);
    for (const key of overlayKeysToClear) {
      inMemoryStore.set(key, null);
    }
  }
}

export const posSessionStorage = {
  getSessionOwner,
  setSessionOwner,
  readCartSnapshot,
  writeCartSnapshot,
  clearCartSnapshot,
  readActiveDraft,
  writeActiveDraft,
  clearActiveDraft,
  getPendingAttempt,
  setPendingAttempt,
  clearPendingAttempt,
  getOrCreatePendingAttempt,
  clearAllPosSessionStorage,
};
