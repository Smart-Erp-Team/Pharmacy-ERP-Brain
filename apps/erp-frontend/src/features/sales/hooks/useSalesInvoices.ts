import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import { keepPreviousDataForSameBranch } from '../../../lib/api/pagination';
import type {
  ListSalesInvoicesParams,
  NormalizedSalesInvoice,
  NormalizedSalesInvoicesSummary,
  NormalizedSalesInvoiceSummary,
  PagedResult,
  SalesInvoicesSummaryQueryParams,
} from '../../../types/api';
import {
  getSalesInvoiceById,
  getSalesInvoicesSummary,
  listSalesInvoices,
} from '../api/salesInvoicesApi';
import { salesKeys } from './salesKeys';

export interface UseSalesInvoicesQueryOptions {
  enabled?: boolean;
}

export function useSalesInvoicesQuery(
  params: ListSalesInvoicesParams = {},
  options: UseSalesInvoicesQueryOptions = {}
): UseQueryResult<PagedResult<NormalizedSalesInvoiceSummary>> {
  return useQuery({
    queryKey: salesKeys.invoices.list(params),
    queryFn: () => listSalesInvoices(params),
    placeholderData: keepPreviousDataForSameBranch(params.branch_id),
    enabled: options.enabled ?? true,
  });
}

export function useSalesInvoicesSummaryQuery(
  params: SalesInvoicesSummaryQueryParams = {},
  options: UseSalesInvoicesQueryOptions = {}
): UseQueryResult<NormalizedSalesInvoicesSummary> {
  return useQuery({
    queryKey: salesKeys.invoices.summary(params),
    queryFn: () => getSalesInvoicesSummary(params),
    placeholderData: keepPreviousDataForSameBranch(params?.branch_id),
    enabled: options.enabled ?? true,
  });
}

export function useSalesInvoiceQuery(
  invoiceId: string | undefined,
  options: UseSalesInvoicesQueryOptions = {}
): UseQueryResult<NormalizedSalesInvoice> {
  const normalizedInvoiceId = invoiceId?.trim() ?? '';

  return useQuery({
    queryKey: salesKeys.invoices.detail(normalizedInvoiceId),
    queryFn: () => {
      if (!normalizedInvoiceId) {
        return Promise.reject(new Error('Invoice ID is required.'));
      }
      return getSalesInvoiceById(normalizedInvoiceId);
    },
    enabled: Boolean(normalizedInvoiceId) && (options.enabled ?? true),
  });
}
