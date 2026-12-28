import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Pagination } from '../../../../components/ui/Pagination';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { resolveBranchLabel } from './invoiceFormatters';
import { SalesInvoiceRow } from './SalesInvoiceRow';
import { SalesInvoicesTableEmptyState } from './SalesInvoicesTableEmptyState';
import { SalesInvoicesTableSkeleton } from './SalesInvoicesTableSkeleton';

export interface SalesInvoicesTableProps {
  invoices: readonly NormalizedSalesInvoiceSummary[];
  branchNameById: ReadonlyMap<string, string>;
  isLoading: boolean;
  showSkeleton?: boolean;
  isUpdating?: boolean;
  isPaginationDisabled?: boolean;
  errorMessage: string | null;
  errorTitle?: string;
  isRetryable?: boolean;
  supportRef?: string;
  hasActiveFilters: boolean;
  page: number;
  pageSize: number;
  totalCount: number | null;
  hasNextPage: boolean;
  buildInvoiceDetailPath: (id: string) => string;
  returnToPath?: string;
  canReturnInvoice?: (invoice: NormalizedSalesInvoiceSummary) => boolean;
  getReturnDisabledReason?: (
    invoice: NormalizedSalesInvoiceSummary
  ) => string | null;
  onReturnInvoice?: (invoice: NormalizedSalesInvoiceSummary) => void;
  onPageChange: (page: number) => void;
  onRetry: () => void;
  onClearFilters: () => void;
}

const BASE_COLUMNS = [
  { label: 'Invoice No', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Issued At', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Branch', numeric: false, skeleton: 'h-4 w-36' },
  { label: 'Status', numeric: false, skeleton: 'h-5 w-32' },
  { label: 'Grand Total', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Paid', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Refunded', numeric: true, skeleton: 'ml-auto h-4 w-20' },
] as const;

const COLUMNS_WITH_ACTIONS = [
  ...BASE_COLUMNS,
  { label: 'Actions', numeric: false, skeleton: 'ml-auto h-7 w-20' },
] as const;

function buildHeaders(showActions: boolean) {
  const columns = showActions ? COLUMNS_WITH_ACTIONS : BASE_COLUMNS;
  return (
    <TableHeader>
      <TableRow>
        {columns.map((col) => (
          <TableHead
            alignRight={col.label === 'Actions'}
            key={col.label}
            numeric={col.numeric}
          >
            {col.label}
          </TableHead>
        ))}
      </TableRow>
    </TableHeader>
  );
}

const HEADERS_BASE = buildHeaders(false);
const HEADERS_WITH_ACTIONS = buildHeaders(true);

export function SalesInvoicesTable(props: SalesInvoicesTableProps) {
  const {
    invoices,
    branchNameById,
    isLoading,
    showSkeleton = true,
    isUpdating = false,
  } = props;
  const { errorMessage, hasActiveFilters, page, pageSize, totalCount } = props;
  const { hasNextPage, buildInvoiceDetailPath } = props;
  const showActions = Boolean(props.onReturnInvoice);
  const columns = showActions ? COLUMNS_WITH_ACTIONS : BASE_COLUMNS;
  const headers = showActions ? HEADERS_WITH_ACTIONS : HEADERS_BASE;

  if (errorMessage) {
    return (
      <div className="p-6">
        <ErrorAlert
          title={props.errorTitle ?? 'Could not load sales invoices'}
          error={{
            title: props.errorTitle,
            message: errorMessage,
            supportRef: props.supportRef,
            isRetryable: props.isRetryable,
          }}
          onRetry={props.isRetryable === false ? undefined : props.onRetry}
        />
      </div>
    );
  }

  if (isLoading) {
    return showSkeleton ? (
      <SalesInvoicesTableSkeleton headers={headers} columns={columns} />
    ) : (
      <div aria-busy="true" className="min-h-40" />
    );
  }

  const showPagination = invoices.length > 0 || page > 1 || hasNextPage;

  return (
    <>
      <UpdatingSurface isUpdating={isUpdating}>
        {invoices.length === 0 ? (
          <SalesInvoicesTableEmptyState
            hasActiveFilters={hasActiveFilters}
            onClearFilters={props.onClearFilters}
          />
        ) : (
          <Table>
            {headers}
            <TableBody>
              {invoices.map((invoice) => {
                const disabledReason = props.getReturnDisabledReason
                  ? props.getReturnDisabledReason(invoice)
                  : props.canReturnInvoice && !props.canReturnInvoice(invoice)
                    ? invoice.payment_status === 'REFUNDED'
                      ? 'Already fully refunded'
                      : 'Returns unavailable'
                    : null;
                return (
                  <SalesInvoiceRow
                    key={invoice.invoice_id}
                    invoice={invoice}
                    branchLabel={resolveBranchLabel(
                      invoice.branch_id,
                      branchNameById
                    )}
                    detailPath={buildInvoiceDetailPath(invoice.invoice_id)}
                    returnToPath={props.returnToPath}
                    showActions={showActions}
                    returnDisabledReason={disabledReason}
                    onReturn={
                      props.onReturnInvoice && !disabledReason
                        ? () => props.onReturnInvoice?.(invoice)
                        : undefined
                    }
                  />
                );
              })}
            </TableBody>
          </Table>
        )}
      </UpdatingSurface>
      {showPagination ? (
        <Pagination
          className="border-border border-t px-4 py-3"
          page={page}
          pageSize={pageSize}
          itemCount={totalCount}
          hasNextPage={hasNextPage}
          isDisabled={props.isPaginationDisabled}
          onPageChange={props.onPageChange}
        />
      ) : null}
    </>
  );
}
