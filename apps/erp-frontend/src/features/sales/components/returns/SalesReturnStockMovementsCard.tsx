import { Alert } from '../../../../components/ui/Alert';
import { Badge } from '../../../../components/ui/Badge';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { EmptyState } from '../../../../components/ui/EmptyState';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import type { NormalizedSalesReturnStockMovement } from '../../../../types/api';
import {
  formatDateTime,
  getMovementStatusBadgeVariant,
  getMovementTypeBadgeVariant,
} from './returnDisplay';

export interface SalesReturnStockMovementsCardProps {
  movements: readonly NormalizedSalesReturnStockMovement[];
}

export function SalesReturnStockMovementsCard({
  movements,
}: SalesReturnStockMovementsCardProps) {
  const hasScrapOut = movements.some(
    (movement) => movement.transaction_type === 'SCRAP_OUT'
  );

  return (
    <Card>
      <CardHeader
        title="Stock movements"
        description="Inventory ledger transactions posted by this return (SALES_RETURN_IN and SCRAP_OUT when scrapped)."
      />
      {hasScrapOut ? (
        <div className="px-4 pt-3">
          <Alert variant="info" title="Dual scrap ledger posting">
            SCRAP disposition posts SALES_RETURN_IN followed by SCRAP_OUT so the
            scrap destination balance returns to 0.
          </Alert>
        </div>
      ) : null}
      {movements.length === 0 ? (
        <EmptyState
          title="No stock movements recorded"
          description="No inventory ledger movements are linked to this sales return."
        />
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Transaction No</TableHead>
              <TableHead>Transaction Type</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Posted At</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {movements.map((movement) => (
              <TableRow key={movement.inventory_txn_id}>
                <TableCell
                  printLabel="Transaction No"
                  className="font-mono font-semibold"
                >
                  {movement.transaction_no}
                </TableCell>
                <TableCell printLabel="Transaction Type">
                  <Badge
                    variant={getMovementTypeBadgeVariant(
                      movement.transaction_type
                    )}
                    dot
                  >
                    {movement.transaction_type}
                  </Badge>
                </TableCell>
                <TableCell printLabel="Status">
                  <Badge
                    variant={getMovementStatusBadgeVariant(movement.status)}
                  >
                    {movement.status}
                  </Badge>
                </TableCell>
                <TableCell printLabel="Posted At">
                  {formatDateTime(movement.posted_at)}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </Card>
  );
}
