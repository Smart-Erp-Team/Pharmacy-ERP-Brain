import { Pagination } from '../../../../components/ui/Pagination';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { formatFallbackEntityLabel } from '../../../../lib/formatters/copyHelpers';
import type { SalesOrderSummary } from '../../../../types/api';
import { SALES_ORDERS_PAGE_SIZE } from '../../schemas/salesOrderSchema';
import { OrdersTableRow } from './OrdersTableRow';

export interface OrdersHistoryTableProps {
  items: readonly SalesOrderSummary[];
  branchNameById: ReadonlyMap<string, string>;
  buildOrderDetailPath: (id: string) => string;
  page: number;
  pageSize?: number;
  totalCount: number | null;
  hasNextPage: boolean;
  isUpdating?: boolean;
  isPaginationDisabled?: boolean;
  onPageChange: (page: number) => void;
}

export function OrdersHistoryTable({
  items,
  branchNameById,
  buildOrderDetailPath,
  page,
  pageSize = SALES_ORDERS_PAGE_SIZE,
  totalCount,
  hasNextPage,
  isUpdating = false,
  isPaginationDisabled = false,
  onPageChange,
}: OrdersHistoryTableProps) {
  return (
    <>
      <UpdatingSurface isUpdating={isUpdating}>
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Order No</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Branch</TableHead>
              <TableHead numeric>Lines</TableHead>
              <TableHead>Created</TableHead>
              <TableHead numeric>Est. Grand Total</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((order) => (
              <OrdersTableRow
                key={order.sales_order_id}
                order={order}
                branchLabel={
                  branchNameById.get(order.branch_id) ??
                  formatFallbackEntityLabel('branch', order.branch_id).label
                }
                detailPath={buildOrderDetailPath(order.sales_order_id)}
              />
            ))}
          </TableBody>
        </Table>
      </UpdatingSurface>
      <TableCardFooter>
        <Pagination
          page={page}
          pageSize={pageSize}
          itemCount={totalCount}
          hasNextPage={hasNextPage}
          isDisabled={isPaginationDisabled}
          onPageChange={onPageChange}
        />
      </TableCardFooter>
    </>
  );
}
