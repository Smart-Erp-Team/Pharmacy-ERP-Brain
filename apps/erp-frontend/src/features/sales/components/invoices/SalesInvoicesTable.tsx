import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { resolveBranchLabel } from './invoiceFormatters';
import { SalesInvoiceRow } from './SalesInvoiceRow';
import { SalesInvoicesTableEmptyState } from './SalesInvoicesTableEmptyState';

export interface SalesInvoicesTableProps {
  invoices: readonly NormalizedSalesInvoiceSummary[];
  branchNameById: ReadonlyMap<string, string>;
  isLoading: boolean;
  isUpdating?: boolean;
  isPaginationDisabled?: boolean;
  errorMessage: string | null;
  hasActiveFilters: boolean;
  page: number;
  pageSize: number;
  totalCount: number | null;
  hasNextPage: boolean;
  buildInvoiceDetailPath: (id: string) => string;
  onPageChange: (page: number) => void;
  onRetry: () => void;
  onClearFilters: () => void;
}

const COLUMNS = [
  { label: 'Invoice No', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Issued At', numeric: false, skeleton: 'h-4 w-32' },
  { label: 'Branch', numeric: false, skeleton: 'h-4 w-36' },
  { label: 'Status', numeric: false, skeleton: 'h-5 w-32' },
  { label: 'Grand Total', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Paid', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Refunded', numeric: true, skeleton: 'ml-auto h-4 w-20' },
  { label: 'Actions', numeric: false, skeleton: 'h-8 w-20' },
] as const;

const HEADERS = (
  <TableHeader>
    <TableRow>
      {COLUMNS.map((col) => (
        <TableHead key={col.label} numeric={col.numeric}>
          {col.label}
        </TableHead>
      ))}
    </TableRow>
  </TableHeader>
);

export function SalesInvoicesTable(props: SalesInvoicesTableProps) {
  const { invoices, branchNameById, isLoading, isUpdating = false } = props;
  const { errorMessage, hasActiveFilters, page, pageSize, totalCount } = props;
  const { hasNextPage, buildInvoiceDetailPath } = props;

  if (errorMessage) {
    return (
      <div className="p-6">
        <Alert variant="danger" title="Could not load sales invoices">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <span>{errorMessage}</span>
            <Button variant="secondary" onClick={props.onRetry}>
              Retry
            </Button>
          </div>
        </Alert>
      </div>
    );
  }

  if (isLoading) {
    return (
      <div role="status" aria-busy="true" aria-label="Loading sales invoices">
        <Table>
          {HEADERS}
          <TableBody>
            {[0, 1, 2, 3, 4].map((row) => (
              <TableRow key={row}>
                {COLUMNS.map((col) => (
                  <TableCell key={col.label} numeric={col.numeric}>
                    <Skeleton className={col.skeleton} />
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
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
            {HEADERS}
            <TableBody>
              {invoices.map((invoice) => (
                <SalesInvoiceRow
                  key={invoice.invoice_id}
                  invoice={invoice}
                  branchLabel={resolveBranchLabel(
                    invoice.branch_id,
                    branchNameById
                  )}
                  detailPath={buildInvoiceDetailPath(invoice.invoice_id)}
                />
              ))}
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
