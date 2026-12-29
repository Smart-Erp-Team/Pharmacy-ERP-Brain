import { useCallback, useEffect, useState, type ChangeEvent } from 'react';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { formatIsoDate } from '../../../lib/dateUtils';
import { pickDefaultSellableUom } from '../../../lib/uomSelection';
import type {
  BarcodeFormatType,
  Product,
  ProductUom,
} from '../../../types/api';
import { useProductUomsQuery } from '../../products';
import {
  filterSellableProductUoms,
  formatCurrencyAmount,
  parsePositiveNumber,
  roundQuantity4,
  type PickedCatalogLineInput,
} from '../schemas/salesOrderSchema';

export {
  isBarcodeLikeQuery,
  normalizeScanCode,
  usePosBarcodeLookup,
  type UsePosBarcodeLookupOptions,
} from './usePosBarcodeLookup';
export {
  CATALOG_PICKER_PAGE_SIZE,
  useCatalogPickerController,
} from './useCatalogPickerController';

export interface PosScanMetadata {
  readonly format: BarcodeFormatType;
  readonly batchNumber: string | null;
  readonly expiresOn: string | null;
}

export interface PosStagedQueueItem {
  readonly queueItemId: string;
  readonly product: Product;
  readonly sellableUoms: readonly ProductUom[];
  readonly selectedUomId: string;
  readonly quantity: number;
  readonly quantityInput: string;
  readonly scanMetadata: PosScanMetadata | null;
}

export interface PosStagingQueueActions {
  readonly syncRowUoms: (
    queueItemId: string,
    uoms: readonly ProductUom[]
  ) => void;
  readonly setRowUom: (queueItemId: string, uomId: string) => void;
  readonly setRowQuantityInput: (queueItemId: string, rawValue: string) => void;
  readonly commitRowQuantityBlur: (queueItemId: string) => void;
  readonly stepRowQuantity: (queueItemId: string, delta: -1 | 1) => void;
  readonly removeRow: (queueItemId: string) => void;
  readonly removeRows: (queueItemIds: readonly string[]) => void;
  readonly clearQueue: () => void;
}

export interface PosStagingRowViewModel {
  readonly uomOptions: ReadonlyArray<{ value: string; label: string }>;
  readonly pickedLine: PickedCatalogLineInput | null;
  readonly isQtyValid: boolean;
  readonly unitPriceFormatted: string;
  readonly lineTotalFormatted: string;
}

export function formatScanBadgeLabel(meta: PosScanMetadata): string {
  const parts: string[] = ['GS1'];
  if (meta.batchNumber) {
    parts.push(`Lot ${meta.batchNumber}`);
  }
  if (meta.expiresOn) {
    parts.push(`Exp ${formatIsoDate(meta.expiresOn, meta.expiresOn)}`);
  }
  return parts.join(' · ');
}

export function parsePositiveDecimalQty(raw: string): number | null {
  return parsePositiveNumber(raw);
}

export function parsePositiveInteger(raw: string): number | null {
  return parsePositiveDecimalQty(raw);
}

export function toPickedCatalogLine(
  item: PosStagedQueueItem
): PickedCatalogLineInput | null {
  const chosenUom = item.sellableUoms.find(
    (uom) => uom.product_uom_id === item.selectedUomId
  );
  const parsedQty = parsePositiveDecimalQty(item.quantityInput);
  if (!chosenUom || parsedQty === null) {
    return null;
  }
  return {
    productId: item.product.product_id,
    productUomId: chosenUom.product_uom_id,
    productName: item.product.name,
    sku: item.product.sku,
    uomCode: chosenUom.uom_code,
    quantity: parsedQty,
    unitPrice: chosenUom.sale_unit_price,
    taxRate: item.product.tax_rate,
  };
}

export function buildStagingRowViewModel(
  item: PosStagedQueueItem,
  currencyCode?: string
): PosStagingRowViewModel {
  const chosenUom = item.sellableUoms.find(
    (uom) => uom.product_uom_id === item.selectedUomId
  );
  const parsedQty = parsePositiveDecimalQty(item.quantityInput);
  const unitPrice = chosenUom?.sale_unit_price ?? null;
  const lineTotal =
    unitPrice !== null && parsedQty !== null
      ? Math.round((parsedQty * unitPrice + Number.EPSILON) * 100) / 100
      : null;

  return {
    uomOptions: item.sellableUoms.map((uom) => ({
      value: uom.product_uom_id,
      label: `${uom.display_name} (${uom.uom_code}) — ${formatCurrencyAmount(uom.sale_unit_price, currencyCode, 'unit')}`,
    })),
    pickedLine: toPickedCatalogLine(item),
    isQtyValid: parsedQty !== null,
    unitPriceFormatted: formatCurrencyAmount(unitPrice, currencyCode, 'unit'),
    lineTotalFormatted: formatCurrencyAmount(lineTotal, currencyCode),
  };
}

export function mergeStagedCatalogLines(
  items: readonly PosStagedQueueItem[]
): PickedCatalogLineInput[] {
  const mergedByKey = new Map<string, PickedCatalogLineInput>();
  for (const item of items) {
    const line = toPickedCatalogLine(item);
    if (!line) {
      continue;
    }
    const key = `${line.productId}:${line.productUomId}`;
    const existing = mergedByKey.get(key);
    if (existing) {
      mergedByKey.set(key, {
        ...existing,
        quantity: roundQuantity4(existing.quantity + line.quantity),
      });
    } else {
      mergedByKey.set(key, line);
    }
  }
  return Array.from(mergedByKey.values());
}

function areUomListsEquivalent(
  current: readonly ProductUom[],
  next: readonly ProductUom[]
): boolean {
  if (current.length !== next.length) {
    return false;
  }
  return current.every(
    (uom, index) =>
      uom.product_uom_id === next[index]?.product_uom_id &&
      uom.sale_unit_price === next[index]?.sale_unit_price &&
      uom.uom_code === next[index]?.uom_code
  );
}

export function usePosStagingQueue() {
  const [items, setItems] = useState<readonly PosStagedQueueItem[]>([]);

  const enqueueProduct = useCallback(
    (product: Product, scanMetadata: PosScanMetadata | null = null) => {
      setItems((prev) => {
        const existingIndex = prev.findIndex(
          (entry) => entry.product.product_id === product.product_id
        );
        if (existingIndex >= 0) {
          return prev.map((entry, index) => {
            if (index !== existingIndex) {
              return entry;
            }
            const nextQty = roundQuantity4(entry.quantity + 1);
            return {
              ...entry,
              quantity: nextQty,
              quantityInput: String(nextQty),
              // Keep the earliest expiry visible when multiple packs share a row.
              scanMetadata:
                entry.scanMetadata?.expiresOn &&
                (!scanMetadata?.expiresOn ||
                  entry.scanMetadata.expiresOn <= scanMetadata.expiresOn)
                  ? entry.scanMetadata
                  : (scanMetadata ?? entry.scanMetadata),
            };
          });
        }
        const sellableUoms = filterSellableProductUoms(product.uoms);
        const defaultUom = pickDefaultSellableUom(sellableUoms);
        return [
          ...prev,
          {
            queueItemId: product.product_id,
            product,
            sellableUoms,
            selectedUomId: defaultUom?.product_uom_id ?? '',
            quantity: 1,
            quantityInput: '1',
            scanMetadata,
          },
        ];
      });
    },
    []
  );

  const syncRowUoms = useCallback(
    (queueItemId: string, rawUoms: readonly ProductUom[]) => {
      setItems((prev) =>
        prev.map((entry) => {
          if (entry.queueItemId !== queueItemId) {
            return entry;
          }
          const sellableUoms = filterSellableProductUoms(rawUoms);
          const stillValid = sellableUoms.some(
            (uom) => uom.product_uom_id === entry.selectedUomId
          );
          const nextUomId = stillValid
            ? entry.selectedUomId
            : (pickDefaultSellableUom(sellableUoms)?.product_uom_id ?? '');
          if (
            nextUomId === entry.selectedUomId &&
            areUomListsEquivalent(entry.sellableUoms, sellableUoms)
          ) {
            return entry;
          }
          return {
            ...entry,
            sellableUoms,
            selectedUomId: nextUomId,
          };
        })
      );
    },
    []
  );

  const setRowUom = useCallback((queueItemId: string, uomId: string) => {
    setItems((prev) =>
      prev.map((entry) =>
        entry.queueItemId === queueItemId
          ? { ...entry, selectedUomId: uomId }
          : entry
      )
    );
  }, []);

  const setRowQuantityInput = useCallback(
    (queueItemId: string, rawValue: string) => {
      const parsed = parsePositiveDecimalQty(rawValue);
      setItems((prev) =>
        prev.map((entry) =>
          entry.queueItemId === queueItemId
            ? {
                ...entry,
                quantityInput: rawValue,
                quantity: parsed ?? entry.quantity,
              }
            : entry
        )
      );
    },
    []
  );

  const commitRowQuantityBlur = useCallback((queueItemId: string) => {
    setItems((prev) =>
      prev.map((entry) => {
        if (entry.queueItemId !== queueItemId) {
          return entry;
        }
        const parsed = parsePositiveDecimalQty(entry.quantityInput);
        if (parsed !== null) {
          return entry.quantityInput === String(parsed)
            ? entry
            : { ...entry, quantity: parsed, quantityInput: String(parsed) };
        }
        return { ...entry, quantityInput: String(entry.quantity) };
      })
    );
  }, []);

  const stepRowQuantity = useCallback((queueItemId: string, delta: -1 | 1) => {
    setItems((prev) =>
      prev.map((entry) => {
        if (entry.queueItemId !== queueItemId) {
          return entry;
        }
        const nextQty = Math.max(
          0.0001,
          roundQuantity4(entry.quantity + delta)
        );
        return {
          ...entry,
          quantity: nextQty,
          quantityInput: String(nextQty),
        };
      })
    );
  }, []);

  const removeRow = useCallback((queueItemId: string) => {
    setItems((prev) =>
      prev.filter((entry) => entry.queueItemId !== queueItemId)
    );
  }, []);

  const removeRows = useCallback((queueItemIds: readonly string[]) => {
    const idSet = new Set(queueItemIds);
    setItems((prev) => prev.filter((entry) => !idSet.has(entry.queueItemId)));
  }, []);

  const clearQueue = useCallback(() => {
    setItems([]);
  }, []);

  return {
    items,
    enqueueProduct,
    actions: {
      syncRowUoms,
      setRowUom,
      setRowQuantityInput,
      commitRowQuantityBlur,
      stepRowQuantity,
      removeRow,
      removeRows,
      clearQueue,
    } satisfies PosStagingQueueActions,
  };
}

export function useStagingRowUoms(
  item: PosStagedQueueItem,
  syncRowUoms: (queueItemId: string, uoms: readonly ProductUom[]) => void
) {
  const needsFetch = item.product.uoms.length === 0;
  const uomsQuery = useProductUomsQuery(
    item.product.product_id,
    { include_inactive: false },
    { enabled: needsFetch }
  );
  const showSkeleton = useDelayedLoading(needsFetch && uomsQuery.isPending);

  useEffect(() => {
    if (needsFetch && uomsQuery.data) {
      syncRowUoms(item.queueItemId, uomsQuery.data);
    }
  }, [item.queueItemId, needsFetch, syncRowUoms, uomsQuery.data]);

  return {
    isPending: needsFetch && uomsQuery.isPending,
    showSkeleton,
    isError: needsFetch && uomsQuery.isError,
    error: needsFetch ? uomsQuery.error : null,
    refetch: () => void uomsQuery.refetch(),
  };
}

export interface PosStagingRowParams {
  readonly item: PosStagedQueueItem;
  readonly currencyCode?: string;
  readonly actions: PosStagingQueueActions;
  readonly onCommitRow: (
    queueItemId: string,
    line: PickedCatalogLineInput
  ) => void;
}

export function useStagingRowController({
  item,
  currencyCode,
  actions,
  onCommitRow,
}: PosStagingRowParams) {
  const { queueItemId: id, product, scanMetadata } = item;
  const uomState = useStagingRowUoms(item, actions.syncRowUoms);
  const vm = buildStagingRowViewModel(item, currencyCode);

  const uomErrorFeedback = uomState.isError
    ? queryErrorFeedback(uomState.error, {
        fallbackTitle: 'Unable to load product units',
        fallbackMessage: `Could not retrieve sellable units for ${product.name}.`,
      })
    : null;

  const alert = uomErrorFeedback
    ? {
        variant: 'danger' as const,
        title: uomErrorFeedback.title,
        message: uomErrorFeedback.message,
        supportRef: uomErrorFeedback.supportRef,
        canRetry: uomErrorFeedback.isRetryable,
      }
    : item.sellableUoms.length === 0
      ? {
          variant: 'warning' as const,
          title: 'No sellable units available',
          message: `${product.name} has no active sellable unit with a sale price.`,
          supportRef: undefined,
          canRetry: false,
        }
      : null;

  return {
    product,
    scanBadge: scanMetadata ? formatScanBadgeLabel(scanMetadata) : null,
    isPending: uomState.isPending,
    showSkeleton: uomState.showSkeleton,
    refetch: uomState.refetch,
    alert,
    vm,
    selectedUomId: item.selectedUomId,
    quantityInput: item.quantityInput,
    canDecrement: item.quantity > 1,
    onRemove: () => actions.removeRow(id),
    onCommit: () => vm.pickedLine && onCommitRow(id, vm.pickedLine),
    onDec: () => actions.stepRowQuantity(id, -1),
    onInc: () => actions.stepRowQuantity(id, 1),
    onBlurQty: () => actions.commitRowQuantityBlur(id),
    onQtyChange: (e: ChangeEvent<HTMLInputElement>) =>
      actions.setRowQuantityInput(id, e.target.value),
    onUomChange: (e: ChangeEvent<HTMLSelectElement>) =>
      actions.setRowUom(id, e.target.value),
  };
}
