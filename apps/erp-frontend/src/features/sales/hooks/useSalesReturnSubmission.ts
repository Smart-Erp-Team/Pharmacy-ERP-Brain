import {
  type ErrorFeedback,
  errorFeedback,
} from '../../../lib/api/errorFormatting';
import { useEffect, useMemo, useState } from 'react';
import { useQueries, useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import type {
  UseFormGetValues,
  UseFormSetError,
  UseFormSetValue,
} from 'react-hook-form';
import { fetchAllPages, MAX_PAGE_SIZE } from '../../../lib/api/pagination';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import { useProductUomsQuery, type ProductUom } from '../../products';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
  NormalizedSalesInvoiceLine,
} from '../../../types/api';
import { getSalesReturnById, listSalesReturns } from '../api/salesReturnsApi';
import {
  buildAllowedReturnUoms,
  pickDefaultReturnUom,
  resolveBaseUomCode,
} from '../components/returns/returnDisplay';
import {
  applySalesReturnFormApiError,
  type SalesReturnErrorMappingContext,
} from '../schemas/salesReturnErrorMapper';
import {
  roundQuantity,
  type SalesReturnFormValues,
} from '../schemas/salesReturnSchema';
import { salesKeys } from './salesKeys';
import {
  salesReturnAttemptScope,
  useCreateSalesReturnMutation,
} from './useSalesReturns';

export interface InvoiceReturnedQuantitiesResult {
  readonly returnedBaseByLineId: ReadonlyMap<string, number>;
  readonly isError: boolean;
  readonly error: unknown;
  readonly isLoading: boolean;
  readonly isLoadingReturned: boolean;
  readonly refetch: () => void;
}

export function useInvoiceReturnedQuantities(
  invoiceId: string
): InvoiceReturnedQuantitiesResult {
  const normalizedInvoiceId = invoiceId.trim();
  const returnsQuery = useQuery({
    queryKey: salesKeys.returns.forInvoiceAll(normalizedInvoiceId),
    queryFn: () =>
      fetchAllPages(
        (page, pageSize) =>
          listSalesReturns({
            invoice_id: normalizedInvoiceId,
            page,
            page_size: pageSize,
          }),
        { pageSize: MAX_PAGE_SIZE }
      ),
    enabled: Boolean(normalizedInvoiceId),
  });

  const postedReturnIds = useMemo(
    () =>
      (returnsQuery.data ?? [])
        .filter((item) => item.status === 'POSTED')
        .map((item) => item.return_id),
    [returnsQuery.data]
  );

  const combined = useQueries({
    queries: postedReturnIds.map((returnId) => ({
      queryKey: salesKeys.returns.detail(returnId),
      queryFn: () => getSalesReturnById(returnId),
      enabled: Boolean(returnId),
    })),
    combine: (results) => {
      const totals = new Map<string, number>();
      let firstError: unknown = null;
      let hasError = false;
      let isLoading = false;
      for (const query of results) {
        if (query.isPending) isLoading = true;
        if (query.isError && !hasError) {
          hasError = true;
          firstError = query.error;
        }
        if (!query.data) continue;
        for (const line of query.data.lines) {
          const previous = totals.get(line.invoice_line_id) ?? 0;
          totals.set(
            line.invoice_line_id,
            roundQuantity(previous + line.quantity_base)
          );
        }
      }
      return {
        returnedBaseByLineId: totals,
        hasError,
        firstError,
        isLoading,
        refetchDetails: () => {
          for (const query of results) {
            if (query.isError) void query.refetch();
          }
        },
      };
    },
  });

  const isLoadingReturned = returnsQuery.isPending || combined.isLoading;
  return {
    returnedBaseByLineId: combined.returnedBaseByLineId,
    isError: returnsQuery.isError || combined.hasError,
    error: returnsQuery.isError ? returnsQuery.error : combined.firstError,
    isLoading: isLoadingReturned,
    isLoadingReturned,
    refetch: () => {
      if (returnsQuery.isError) {
        void returnsQuery.refetch();
      } else {
        combined.refetchDetails();
      }
    },
  };
}

function buildErrorContext(
  getValues?: UseFormGetValues<SalesReturnFormValues>
): SalesReturnErrorMappingContext {
  if (!getValues) {
    return {};
  }
  const values = getValues();
  const selectedLineIndices: number[] = [];
  values.lines.forEach((line, index) => {
    if (line.selected) {
      selectedLineIndices.push(index);
    }
  });
  return {
    selectedLineIndices,
    reasonChoice: values.reason_code,
  };
}

export function useSalesReturnSubmission(
  invoice: NormalizedSalesInvoice,
  buildReturnDetailPath: (id: string) => string,
  setError: UseFormSetError<SalesReturnFormValues>,
  getValues?: UseFormGetValues<SalesReturnFormValues>
) {
  const navigate = useNavigate();
  const mutation = useCreateSalesReturnMutation();
  const scope = salesReturnAttemptScope(invoice.branch_id, invoice.invoice_id);
  const [pending, setPending] = useState(() =>
    posSessionStorage.getPendingAttempt(scope)
  );
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  async function submit(
    payload: CreateSalesReturnRequest,
    retryPendingKey?: string,
    mappingContext?: SalesReturnErrorMappingContext
  ) {
    setSubmitError(null);
    try {
      const created = await mutation.mutateAsync({
        branchId: invoice.branch_id,
        payload,
        retryPendingKey,
      });
      navigate(buildReturnDetailPath(created.return_id));
    } catch (error) {
      setPending(posSessionStorage.getPendingAttempt(scope));
      const resolvedContext = mappingContext ?? buildErrorContext(getValues);
      setSubmitError(
        errorFeedback(
          error,
          applySalesReturnFormApiError(error, setError, resolvedContext)
        )
      );
    }
  }

  function discardPending() {
    posSessionStorage.clearPendingAttempt(scope);
    setPending(null);
    setSubmitError(null);
  }

  return {
    submit,
    discardPending,
    pending,
    submitError,
    isPending: mutation.isPending,
  };
}

export interface UseReturnLineUomsParams {
  index: number;
  soldLine: NormalizedSalesInvoiceLine | undefined;
  remainingReturnableBase: number;
  setValue: UseFormSetValue<SalesReturnFormValues>;
  dirtyUom?: boolean;
  dirtyQty?: boolean;
  dirtySelected?: boolean;
}

export interface UseReturnLineUomsResult {
  allowedUoms: readonly ProductUom[];
  baseUomCode: string;
  uomsUnavailable: boolean;
}

export function useReturnLineUoms({
  index,
  soldLine,
  remainingReturnableBase,
  setValue,
  dirtyUom,
}: UseReturnLineUomsParams): UseReturnLineUomsResult {
  const uomsQuery = useProductUomsQuery(soldLine?.product_id, {
    include_inactive: true,
  });
  const allowedUoms = useMemo(
    () => (soldLine ? buildAllowedReturnUoms(soldLine, uomsQuery.data) : []),
    [soldLine, uomsQuery.data]
  );
  const baseUomCode = useMemo(
    () => (soldLine ? resolveBaseUomCode(allowedUoms, soldLine) : 'base units'),
    [allowedUoms, soldLine]
  );

  const isReturnable = remainingReturnableBase > 0;
  useEffect(() => {
    setValue(`lines.${index}.max_returnable_base`, remainingReturnableBase);
    if (!soldLine) return;
    if (!isReturnable) {
      setValue(`lines.${index}.selected`, false);
      setValue(`lines.${index}.entered_qty`, '');
      return;
    }
    if (!dirtyUom) {
      const best = pickDefaultReturnUom(
        allowedUoms,
        soldLine,
        remainingReturnableBase
      );
      if (best) {
        setValue(`lines.${index}.entered_uom_id`, best.product_uom_id);
        setValue(`lines.${index}.conversion_to_base`, best.conversion_to_base);
      }
    }
  }, [
    allowedUoms,
    dirtyUom,
    index,
    isReturnable,
    remainingReturnableBase,
    setValue,
    soldLine,
  ]);

  return {
    allowedUoms,
    baseUomCode,
    uomsUnavailable: uomsQuery.isError,
  };
}

export function useOutsideContainerDismiss(
  containerRef: React.RefObject<HTMLElement | null>,
  isOpen: boolean,
  onDismiss: () => void
) {
  useEffect(() => {
    if (!isOpen) return;
    const handleOutside = (event: MouseEvent) => {
      if (
        containerRef.current &&
        event.target instanceof Node &&
        !containerRef.current.contains(event.target)
      ) {
        onDismiss();
      }
    };
    document.addEventListener('mousedown', handleOutside);
    return () => document.removeEventListener('mousedown', handleOutside);
  }, [containerRef, isOpen, onDismiss]);
}
