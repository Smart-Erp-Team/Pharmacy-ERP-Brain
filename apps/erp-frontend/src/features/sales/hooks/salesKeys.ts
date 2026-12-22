/**
 * Pharmacy ERP — Stage 2 Sales, Invoices & Returns Query Keys Factory
 *
 * Single source of truth for TanStack Query keys in `features/sales`
 * (`STRUCTURE.md §§1, 4` and skill `api-server-state`).
 */

import type {
  ListSalesInvoicesParams,
  ListSalesOrdersParams,
  ListSalesReturnsParams,
  SalesInvoicesSummaryQueryParams,
} from '../../../types/api';

export type {
  ListSalesInvoicesParams,
  ListSalesOrdersParams,
  ListSalesReturnsParams,
  SalesInvoicesSummaryQueryParams,
};

export const salesKeys = {
  all: ['sales'] as const,
  orders: {
    all: ['sales', 'orders'] as const,
    lists: () => [...salesKeys.orders.all, 'list'] as const,
    list: (params: ListSalesOrdersParams = {}) =>
      [...salesKeys.orders.lists(), params] as const,
    details: () => [...salesKeys.orders.all, 'detail'] as const,
    detail: (id: string) => [...salesKeys.orders.details(), id] as const,
  },
  invoices: {
    all: ['sales', 'invoices'] as const,
    lists: () => [...salesKeys.invoices.all, 'list'] as const,
    list: (params: ListSalesInvoicesParams = {}) =>
      [...salesKeys.invoices.lists(), params] as const,
    summaries: () => [...salesKeys.invoices.all, 'summary'] as const,
    summary: (params: SalesInvoicesSummaryQueryParams = {}) =>
      [...salesKeys.invoices.summaries(), params] as const,
    details: () => [...salesKeys.invoices.all, 'detail'] as const,
    detail: (id: string) => [...salesKeys.invoices.details(), id] as const,
  },
  returns: {
    all: ['sales', 'returns'] as const,
    lists: () => [...salesKeys.returns.all, 'list'] as const,
    list: (params: ListSalesReturnsParams = {}) =>
      [...salesKeys.returns.lists(), params] as const,
    forInvoiceAll: (invoiceId: string) =>
      [...salesKeys.returns.lists(), 'all-for-invoice', invoiceId] as const,
    details: () => [...salesKeys.returns.all, 'detail'] as const,
    detail: (id: string) => [...salesKeys.returns.details(), id] as const,
    approvers: () => [...salesKeys.returns.all, 'eligible-approvers'] as const,
    eligibleApprovers: (branchId: string) =>
      [...salesKeys.returns.approvers(), branchId] as const,
  },
} as const;
