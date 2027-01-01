import { useCallback, useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useShallow } from 'zustand/react/shallow';
import { ApiClientError } from '../../../lib/api/client';
import {
  type ErrorFeedback,
  formatFriendlyApiErrorMessage,
  getApiErrorTitle,
  getServerSupportTraceId,
  isTechnicalProtocolField,
} from '../../../lib/api/errorFormatting';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import { toast } from '../../../lib/toast';
import { pickDefaultSellableUom } from '../../../lib/uomSelection';
import {
  calculateCartPreviewTotals,
  flushCartPersistence,
  useCartStore,
  type CartItem,
} from '../../../stores/cartStore';
import type {
  NormalizedSalesOrder,
  Product,
  ProductUom,
} from '../../../types/api';
import { useProductUomsLookup } from '../../products';
import { getSalesOrderById } from '../api/salesOrdersApi';
import { CHECKOUT_OPERATION } from '../schemas/checkoutSchema';
import {
  cartItemsToOrderLineValues,
  filterSellableProductUoms,
  toCreateSalesOrderPayload,
} from '../schemas/salesOrderSchema';
import { salesKeys } from './salesKeys';
import {
  useCancelSalesOrderMutation,
  useCreateSalesOrderMutation,
  useReplaceSalesOrderLinesMutation,
  useSalesOrderQuery,
} from './useSalesOrders';
import type { PosScanMetadata } from './usePosStagingQueue';

export interface QuickPosDraftState {
  readonly order: NormalizedSalesOrder | null;
  readonly signature: string | null;
}

export interface UseQuickPosControllerOptions {
  readonly userId: string;
  readonly organizationId: string | null;
  readonly branchId: string;
  readonly isBranchActive: boolean;
  readonly resumeOrderId: string | null;
  readonly onResumeConsumed: () => void;
  readonly focusSearch: () => void;
}

function buildCartSignature(
  branchId: string,
  items: readonly CartItem[]
): string {
  return JSON.stringify(
    toCreateSalesOrderPayload(branchId, {
      lines: cartItemsToOrderLineValues(items),
    })
  );
}

function mapOrderToCartItems(order: NormalizedSalesOrder): CartItem[] {
  return order.lines.map((line) => ({
    productId: line.product_id,
    productUomId: line.product_uom_id,
    productName:
      line.product_name ??
      line.product_sku ??
      formatFallbackEntityLabel('product', line.product_id).label,
    uomName: line.uom_code ?? '',
    sku: line.product_sku ?? '',
    quantity: line.entered_qty,
    unitPrice: line.unit_price_snapshot,
    taxRate: line.tax_rate_snapshot,
  }));
}

function buildCartItemFromProduct(
  product: Product,
  uoms: readonly ProductUom[]
): CartItem | null {
  const defaultUom = pickDefaultSellableUom(filterSellableProductUoms(uoms));
  if (!defaultUom || defaultUom.sale_unit_price === null) {
    return null;
  }
  return {
    productId: product.product_id,
    productUomId: defaultUom.product_uom_id,
    productName: product.name,
    uomName: defaultUom.uom_code,
    sku: product.sku,
    quantity: 1,
    unitPrice: defaultUom.sale_unit_price,
    taxRate: product.tax_rate,
  };
}

function buildQuickPosErrorFeedback(
  error: unknown,
  fallbackMessage: string,
  fallbackTitle = 'Action needed'
): ErrorFeedback {
  const details =
    error instanceof ApiClientError
      ? error.details
          .filter((detail) => !isTechnicalProtocolField(detail.field))
          .map((detail) => detail.issue)
      : undefined;
  return {
    title: getApiErrorTitle(error, fallbackTitle),
    message: formatFriendlyApiErrorMessage(error, fallbackMessage, details),
    supportRef: getServerSupportTraceId(error),
  };
}

export function useQuickPosController({
  userId,
  organizationId,
  branchId,
  isBranchActive,
  resumeOrderId,
  onResumeConsumed,
  focusSearch,
}: UseQuickPosControllerOptions) {
  const queryClient = useQueryClient();
  const { fetchUoms, isLoading: isResolvingProduct } = useProductUomsLookup();
  const cart = useCartStore(
    useShallow((state) => ({
      items: state.items,
      setScope: state.setScope,
      addItem: state.addItem,
      updateQuantity: state.updateQuantity,
      replaceItems: state.replaceItems,
      replaceItemUom: state.replaceItemUom,
      removeItem: state.removeItem,
      clearCart: state.clearCart,
      clearSubmittedCart: state.clearSubmittedCart,
    }))
  );

  const createMutation = useCreateSalesOrderMutation();
  const replaceLinesMutation = useReplaceSalesOrderLinesMutation();
  const cancelMutation = useCancelSalesOrderMutation();
  const submittingRef = useRef(false);
  const resumedIdRef = useRef<string | null>(null);

  const [draftState, setDraftState] = useState<QuickPosDraftState>({
    order: null,
    signature: null,
  });
  const [scanBadges, setScanBadges] = useState<
    ReadonlyMap<string, PosScanMetadata>
  >(() => new Map());
  const [actionError, setActionError] = useState<ErrorFeedback | null>(null);
  const [lineShortages, setLineShortages] = useState<
    ReadonlyMap<number, string>
  >(() => new Map());
  const [isPaymentOpen, setIsPaymentOpen] = useState(false);
  const [isHeldDrawerOpen, setIsHeldDrawerOpen] = useState(false);
  const [isClearModalOpen, setIsClearModalOpen] = useState(false);
  const [isResuming, setIsResuming] = useState(false);

  const storedDraft = branchId
    ? posSessionStorage.readActiveDraft(branchId, userId, organizationId)
    : null;
  const hydrateDraftQuery = useSalesOrderQuery(storedDraft?.orderId, {
    enabled:
      Boolean(storedDraft?.orderId) &&
      draftState.order?.sales_order_id !== storedDraft?.orderId,
  });

  // Scope cart store whenever user or branch changes (component remounts via key).
  useEffect(() => {
    cart.setScope(userId, branchId);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [userId, branchId]);

  // Clear stale stored draft pointer if server says it is no longer a branch DRAFT.
  useEffect(() => {
    const loaded = hydrateDraftQuery.data;
    if (!loaded || !storedDraft) return;
    if (
      loaded.sales_order_id === storedDraft.orderId &&
      (loaded.order_status !== 'DRAFT' || loaded.branch_id !== branchId)
    ) {
      posSessionStorage.clearActiveDraft(branchId, userId, organizationId);
    }
  }, [branchId, hydrateDraftQuery.data, organizationId, storedDraft, userId]);

  const hydratedDraft: QuickPosDraftState | null =
    storedDraft &&
    hydrateDraftQuery.data &&
    hydrateDraftQuery.data.sales_order_id === storedDraft.orderId &&
    hydrateDraftQuery.data.order_status === 'DRAFT' &&
    hydrateDraftQuery.data.branch_id === branchId
      ? { order: hydrateDraftQuery.data, signature: storedDraft.signature }
      : null;
  const activeDraft = draftState.order
    ? draftState
    : (hydratedDraft ?? draftState);

  const clearShortages = useCallback(() => {
    setLineShortages((prev) => (prev.size === 0 ? prev : new Map()));
    setActionError(null);
  }, []);

  const addProductToCart = useCallback(
    (
      product: Product,
      scanMetadata: PosScanMetadata | null = null
    ): boolean | 'pending' => {
      if (!product.is_active) {
        toast.warning(`${product.name} is inactive and cannot be sold.`);
        return false;
      }
      clearShortages();
      if (product.uoms.length === 0) {
        void fetchUoms(product.product_id, { include_inactive: false })
          .then((uoms) => {
            const item = buildCartItemFromProduct(product, uoms);
            if (!item) {
              toast.warning(
                `${product.name} has no active sellable unit with a price.`
              );
              return;
            }
            cart.addItem(item);
            if (scanMetadata) {
              setScanBadges((prev) => {
                const next = new Map(prev);
                next.set(item.productId, scanMetadata);
                return next;
              });
            }
            toast.success(`Added ${product.name}`);
            focusSearch();
          })
          .catch((error: unknown) => {
            toast.error(
              formatFriendlyApiErrorMessage(
                error,
                `Unable to load selling units for ${product.name}.`
              ),
              { supportRef: getServerSupportTraceId(error) }
            );
          });
        return 'pending';
      }
      const item = buildCartItemFromProduct(product, product.uoms);
      if (!item) {
        toast.warning(
          `${product.name} has no active sellable unit with a price.`
        );
        return false;
      }
      const added = cart.addItem(item);
      if (added && scanMetadata) {
        setScanBadges((prev) => {
          const next = new Map(prev);
          next.set(item.productId, scanMetadata);
          return next;
        });
      }
      return added;
    },
    [cart, clearShortages, fetchUoms, focusSearch]
  );

  const resumeHeldOrder = useCallback(
    async (orderId: string) => {
      const normalized = orderId.trim();
      if (!normalized || !branchId) return;
      setIsResuming(true);
      setActionError(null);
      try {
        const order = await queryClient.fetchQuery({
          queryKey: salesKeys.orders.detail(normalized),
          queryFn: () => getSalesOrderById(normalized),
        });
        if (order.branch_id !== branchId) {
          toast.warning('That held sale belongs to a different branch.');
          return;
        }
        if (order.order_status !== 'DRAFT') {
          toast.info(`Order ${order.order_no} is no longer held.`);
          return;
        }
        const nextItems = mapOrderToCartItems(order);
        cart.replaceItems(userId, branchId, nextItems);
        const signature = buildCartSignature(branchId, nextItems);
        setDraftState({ order, signature });
        posSessionStorage.writeActiveDraft(
          { orderId: order.sales_order_id, branchId, signature },
          userId,
          organizationId
        );
        setLineShortages(new Map());
        setIsHeldDrawerOpen(false);
        toast.success(`Resumed held sale ${order.order_no}`);
        focusSearch();
      } catch (error: unknown) {
        const feedback = buildQuickPosErrorFeedback(
          error,
          'Unable to load held sale.'
        );
        toast.error(feedback.message, { supportRef: feedback.supportRef });
      } finally {
        setIsResuming(false);
      }
    },
    [branchId, cart, focusSearch, organizationId, queryClient, userId]
  );

  // Hydrate `?resume=<orderId>` once and strip the query param.
  useEffect(() => {
    if (!resumeOrderId || !branchId || resumedIdRef.current === resumeOrderId) {
      return;
    }
    resumedIdRef.current = resumeOrderId;
    void resumeHeldOrder(resumeOrderId).finally(() => {
      onResumeConsumed();
    });
  }, [branchId, onResumeConsumed, resumeHeldOrder, resumeOrderId]);

  const createOrSyncDraft =
    useCallback(async (): Promise<NormalizedSalesOrder | null> => {
      flushCartPersistence();
      const liveItems = useCartStore.getState().items;
      if (!branchId || !isBranchActive || liveItems.length === 0) {
        return null;
      }
      const payload = toCreateSalesOrderPayload(branchId, {
        lines: cartItemsToOrderLineValues(liveItems),
      });
      const signature = JSON.stringify(payload);
      const currentDraft = activeDraft.order;

      if (currentDraft && currentDraft.order_status === 'DRAFT') {
        if (activeDraft.signature === signature) {
          return currentDraft;
        }
        const pendingCheckout = posSessionStorage.getPendingAttempt({
          branchId,
          operation: CHECKOUT_OPERATION,
          entityId: currentDraft.sales_order_id,
        });
        if (pendingCheckout) {
          setActionError({
            title: 'Payment still processing',
            message: `A previous payment for ${currentDraft.order_no} is still processing. Retry payment or check Sales & Returns before changing items.`,
          });
          return null;
        }
        const updated = await replaceLinesMutation.mutateAsync({
          orderId: currentDraft.sales_order_id,
          branchId,
          payload: { lines: payload.lines },
        });
        setDraftState({ order: updated, signature });
        posSessionStorage.writeActiveDraft(
          { orderId: updated.sales_order_id, branchId, signature },
          userId,
          organizationId
        );
        return updated;
      }

      const created = await createMutation.mutateAsync({ payload });
      setDraftState({ order: created, signature });
      posSessionStorage.writeActiveDraft(
        { orderId: created.sales_order_id, branchId, signature },
        userId,
        organizationId
      );
      return created;
    }, [
      activeDraft.order,
      activeDraft.signature,
      branchId,
      createMutation,
      isBranchActive,
      organizationId,
      replaceLinesMutation,
      userId,
    ]);

  const holdCurrentSale = useCallback(async () => {
    if (submittingRef.current || cart.items.length === 0 || !isBranchActive) {
      return;
    }
    submittingRef.current = true;
    setActionError(null);
    try {
      const snapshot = [...useCartStore.getState().items];
      const order = await createOrSyncDraft();
      if (!order) return;
      cart.clearSubmittedCart(userId, branchId, snapshot);
      setDraftState({ order: null, signature: null });
      posSessionStorage.clearActiveDraft(branchId, userId, organizationId);
      setScanBadges(new Map());
      setLineShortages(new Map());
      toast.success(`Sale held (${order.order_no})`);
      focusSearch();
    } catch (error: unknown) {
      setActionError(
        buildQuickPosErrorFeedback(
          error,
          'Unable to hold sale. Please try again.',
          'Could not hold sale'
        )
      );
    } finally {
      submittingRef.current = false;
    }
  }, [
    branchId,
    cart,
    createOrSyncDraft,
    focusSearch,
    isBranchActive,
    organizationId,
    userId,
  ]);

  const handleCheckoutSuccess = useCallback(
    (submittedItems: readonly CartItem[]) => {
      cart.clearSubmittedCart(userId, branchId, submittedItems);
      setDraftState({ order: null, signature: null });
      posSessionStorage.clearActiveDraft(branchId, userId, organizationId);
      setScanBadges(new Map());
      setLineShortages(new Map());
      setActionError(null);
    },
    [branchId, cart, organizationId, userId]
  );

  const handleRequestClear = useCallback(() => {
    if (cart.items.length === 0 && !activeDraft.order) return;
    if (activeDraft.order) {
      setIsClearModalOpen(true);
      return;
    }
    cart.clearCart();
    setScanBadges(new Map());
    clearShortages();
    focusSearch();
  }, [activeDraft.order, cart, clearShortages, focusSearch]);

  const handleKeepHeldAndClear = useCallback(() => {
    cart.clearCart();
    setDraftState({ order: null, signature: null });
    posSessionStorage.clearActiveDraft(branchId, userId, organizationId);
    setScanBadges(new Map());
    clearShortages();
    setIsClearModalOpen(false);
    focusSearch();
  }, [branchId, cart, clearShortages, focusSearch, organizationId, userId]);

  const handleCancelHeldAndClear = useCallback(async () => {
    const draft = activeDraft.order;
    if (!draft || submittingRef.current) return;
    submittingRef.current = true;
    try {
      await cancelMutation.mutateAsync({
        orderId: draft.sales_order_id,
        branchId,
      });
      toast.success(`Held sale ${draft.order_no} cancelled.`);
      handleKeepHeldAndClear();
    } catch (error: unknown) {
      const feedback = buildQuickPosErrorFeedback(
        error,
        'Unable to cancel held sale.'
      );
      toast.error(feedback.message, { supportRef: feedback.supportRef });
    } finally {
      submittingRef.current = false;
    }
  }, [activeDraft.order, branchId, cancelMutation, handleKeepHeldAndClear]);

  const startNewSale = useCallback(() => {
    setIsPaymentOpen(false);
    setActionError(null);
    setLineShortages(new Map());
    focusSearch();
  }, [focusSearch]);

  const previewTotals = calculateCartPreviewTotals(cart.items);
  const isBusy =
    createMutation.isPending ||
    replaceLinesMutation.isPending ||
    cancelMutation.isPending ||
    isResuming;

  return {
    items: cart.items,
    previewTotals,
    activeDraftOrder: activeDraft.order,
    scanBadges,
    actionError,
    setActionError,
    lineShortages,
    setLineShortages,
    clearShortages,
    isBusy,
    isResolvingProduct,
    isPaymentOpen,
    setIsPaymentOpen,
    isHeldDrawerOpen,
    setIsHeldDrawerOpen,
    isClearModalOpen,
    setIsClearModalOpen,
    addProductToCart,
    updateQuantity: cart.updateQuantity,
    replaceItemUom: (productId: string, oldUomId: string, nextItem: CartItem) =>
      cart.replaceItemUom(userId, branchId, productId, oldUomId, nextItem),
    removeItem: (productId: string, productUomId: string) => {
      clearShortages();
      cart.removeItem(productId, productUomId);
    },
    createOrSyncDraft,
    holdCurrentSale,
    resumeHeldOrder,
    handleCheckoutSuccess,
    handleRequestClear,
    handleKeepHeldAndClear,
    handleCancelHeldAndClear,
    startNewSale,
    scannerEnabled: !isPaymentOpen && !isHeldDrawerOpen && !isClearModalOpen,
  };
}
