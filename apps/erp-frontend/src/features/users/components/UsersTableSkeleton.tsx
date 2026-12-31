import type { ReactNode } from 'react';
import { Skeleton } from '../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableRow,
} from '../../../components/ui/Table';

export interface UsersTableSkeletonProps {
  readonly headers: ReactNode;
  readonly tableClassName: string;
  readonly columns: readonly {
    readonly label: string;
    readonly skeleton: string;
  }[];
  readonly showRows: boolean;
}

export function UsersTableSkeleton({
  headers,
  tableClassName,
  columns,
  showRows,
}: UsersTableSkeletonProps) {
  if (!showRows) {
    return (
      <div aria-busy="true" className="min-h-[320px]">
        <Table className={tableClassName}>{headers}</Table>
      </div>
    );
  }
  return (
    <div
      role="status"
      aria-busy="true"
      aria-label="Loading user accounts"
      className="min-h-[320px]"
    >
      <Table className={tableClassName}>
        {headers}
        <TableBody>
          {[0, 1, 2, 3].map((row) => (
            <TableRow key={row}>
              {columns.map((col) => (
                <TableCell key={col.label}>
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
