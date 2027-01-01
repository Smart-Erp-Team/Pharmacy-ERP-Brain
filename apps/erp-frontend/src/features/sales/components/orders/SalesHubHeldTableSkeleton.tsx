import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';

export interface SalesHubHeldTableSkeletonProps {
  showActions: boolean;
}

export function SalesHubHeldTableSkeleton({
  showActions,
}: SalesHubHeldTableSkeletonProps) {
  return (
    <div role="status" aria-busy="true" aria-label="Loading held sales">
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
          {[0, 1, 2, 3, 4].map((row) => (
            <TableRow key={row}>
              <TableCell>
                <Skeleton className="h-4 w-28" />
              </TableCell>
              <TableCell>
                <Skeleton className="h-4 w-32" />
              </TableCell>
              <TableCell numeric>
                <Skeleton className="ml-auto h-4 w-10" />
              </TableCell>
              <TableCell>
                <Skeleton className="h-4 w-32" />
              </TableCell>
              <TableCell numeric>
                <Skeleton className="ml-auto h-4 w-20" />
              </TableCell>
              {showActions ? (
                <TableCell className="text-right">
                  <Skeleton className="ml-auto h-7 w-20" />
                </TableCell>
              ) : null}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  );
}
