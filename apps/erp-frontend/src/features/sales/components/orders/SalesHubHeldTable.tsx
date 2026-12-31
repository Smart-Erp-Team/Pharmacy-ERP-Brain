import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../../components/ui/buttonStyles';
import { Pagination } from '../../../../components/ui/Pagination';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import { formatUtcTimestamp } from '../../../../lib/dateUtils';
import { formatFallbackEntityLabel } from '../../../../lib/formatters/copyHelpers';
import { createDetailReturnState } from '../../../../lib/navigationState';
import type { NormalizedSalesOrderSummary } from '../../../../types/api';
import {
  SALES_ORDERS_PAGE_SIZE,
  formatCurrencyAmount,
} from '../../schemas/salesOrderSchema';

export interface SalesHubHeldTableProps {
  items: readonly NormalizedSalesOrderSummary[];
  branchNameById: ReadonlyMap<string, string>;
  showActions: boolean;
  ordersPath: string;
  invoicesPath?: string;
  buildOrderDetailPath: (id: string) => string;
  page: number;
  totalCount: number | null;
  hasNextPage: boolean;
  isUpdating: boolean;
  isPaginationDisabled: boolean;
  onPageChange: (page: number) => void;
}

export function SalesHubHeldTable({
  items,
  branchNameById,
  showActions,
  ordersPath,
  invoicesPath,
  buildOrderDetailPath,
  page,
  totalCount,
  hasNextPage,
  isUpdating,
  isPaginationDisabled,
  onPageChange,
}: SalesHubHeldTableProps) {
  return (
    <>
      <UpdatingSurface isUpdating={isUpdating}>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Order No</TableHead>
              <TableHead>Branch</TableHead>
              <TableHead numeric>Items</TableHead>
              <TableHead>Created</TableHead>
              <TableHead numeric>Total</TableHead>
              {showActions ? <TableHead alignRight>Actions</TableHead> : null}
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((order) => {
              const fallback = formatFallbackEntityLabel(
                'branch',
                order.branch_id
              );
              const branchLabel =
                branchNameById.get(order.branch_id) ?? fallback.label;
              const detailPath = buildOrderDetailPath(order.sales_order_id);
              const detailState = createDetailReturnState(
                `${invoicesPath ?? ordersPath}?tab=held`,
                'Back to Held & Cancelled'
              );
              return (
                <TableRow key={order.sales_order_id}>
                  <TableCell className="font-mono font-semibold">
                    <Link
                      to={detailPath}
                      state={detailState}
                      className="text-primary hover:underline"
                    >
                      {order.order_no}
                    </Link>
                  </TableCell>
                  <TableCell className="text-text-secondary">
                    {branchLabel}
                  </TableCell>
                  <TableCell numeric className="tabular-nums">
                    {order.line_count}
                  </TableCell>
                  <TableCell className="text-text-secondary tabular-nums">
                    {formatUtcTimestamp(order.created_at)}
                  </TableCell>
                  <TableCell
                    numeric
                    className="font-sans font-semibold tabular-nums"
                  >
                    {formatCurrencyAmount(
                      order.estimated_grand_total,
                      order.currency_code
                    )}
                  </TableCell>
                  {showActions ? (
                    <TableCell className="text-right">
                      <Link
                        to={`${ordersPath}?resume=${encodeURIComponent(order.sales_order_id)}`}
                        className={buttonVariants({
                          variant: 'secondary',
                          size: 'xs',
                          className: 'min-w-20',
                        })}
                      >
                        Resume
                      </Link>
                    </TableCell>
                  ) : null}
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      </UpdatingSurface>
      <TableCardFooter>
        <Pagination
          page={page}
          pageSize={SALES_ORDERS_PAGE_SIZE}
          itemCount={totalCount}
          hasNextPage={hasNextPage}
          isDisabled={isPaginationDisabled}
          onPageChange={onPageChange}
        />
      </TableCardFooter>
    </>
  );
}
