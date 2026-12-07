import type { ReactNode } from 'react';
import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableRow,
} from '../../../../components/ui/Table';

export interface SalesInvoiceTableColumn {
  readonly label: string;
  readonly numeric: boolean;
  readonly skeleton: string;
}

export interface SalesInvoicesTableSkeletonProps {
  headers: ReactNode;
  columns: readonly SalesInvoiceTableColumn[];
}

export function SalesInvoicesTableSkeleton({
  headers,
  columns,
}: SalesInvoicesTableSkeletonProps) {
  return (
    <div role="status" aria-busy="true" aria-label="Loading sales invoices">
      <Table>
        {headers}
        <TableBody>
          {[0, 1, 2, 3, 4].map((row) => (
            <TableRow key={row}>
              {columns.map((col) => (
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
