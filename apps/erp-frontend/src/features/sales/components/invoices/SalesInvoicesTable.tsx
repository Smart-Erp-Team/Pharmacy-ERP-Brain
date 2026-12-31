import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Pagination } from '../../../../components/ui/Pagination';
import { Table, TableBody } from '../../../../components/ui/Table';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { resolveBranchLabel } from './invoiceFormatters';
import {
  INVOICE_BASE_COLUMNS,
  INVOICE_COLUMNS_WITH_ACTIONS,
  resolveInvoiceReturnDisabledReason,
} from './salesInvoiceColumns';
import { SalesInvoiceRow } from './SalesInvoiceRow';
import { SalesInvoicesTableEmptyState } from './SalesInvoicesTableEmptyState';
import { buildSalesInvoicesTableHeader } from './SalesInvoicesTableHeader';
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

const HEADERS_BASE = buildSalesInvoicesTableHeader(false);
const HEADERS_WITH_ACTIONS = buildSalesInvoicesTableHeader(true);

export function SalesInvoicesTable(props: SalesInvoicesTableProps) {
  const { invoices, branchNameById, isLoading, showSkeleton = true } = props;
  const showActions = Boolean(props.onReturnInvoice);
  const columns = showActions
    ? INVOICE_COLUMNS_WITH_ACTIONS
    : INVOICE_BASE_COLUMNS;
  const headers = showActions ? HEADERS_WITH_ACTIONS : HEADERS_BASE;

  if (props.errorMessage) {
    return (
      <div className="p-6">
        <ErrorAlert
          title={props.errorTitle ?? 'Could not load sales invoices'}
          error={{
            title: props.errorTitle,
            message: props.errorMessage,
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

  const showPagination =
    invoices.length > 0 || props.page > 1 || props.hasNextPage;

  return (
    <>
      <UpdatingSurface isUpdating={props.isUpdating ?? false}>
        {invoices.length === 0 ? (
          <SalesInvoicesTableEmptyState
            hasActiveFilters={props.hasActiveFilters}
            onClearFilters={props.onClearFilters}
          />
        ) : (
          <Table>
            {headers}
            <TableBody>
              {invoices.map((invoice) => {
                const disabledReason = resolveInvoiceReturnDisabledReason(
                  invoice,
                  props.getReturnDisabledReason,
                  props.canReturnInvoice
                );
                return (
                  <SalesInvoiceRow
                    key={invoice.invoice_id}
                    invoice={invoice}
                    branchLabel={resolveBranchLabel(
                      invoice.branch_id,
                      branchNameById
                    )}
                    detailPath={props.buildInvoiceDetailPath(
                      invoice.invoice_id
                    )}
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
        <TableCardFooter>
          <Pagination
            page={props.page}
            pageSize={props.pageSize}
            itemCount={props.totalCount}
            hasNextPage={props.hasNextPage}
            isDisabled={props.isPaginationDisabled}
            onPageChange={props.onPageChange}
          />
        </TableCardFooter>
      ) : null}
    </>
  );
}
