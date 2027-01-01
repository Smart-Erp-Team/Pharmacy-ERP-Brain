import { Badge } from '../../../../components/ui/Badge';
import { getSalesOrderStatusLabel } from '../../../../lib/formatters/enumLabels';
import type { SalesOrderStatus } from '../../../../types/api';
import { getOrderStatusBadgeVariant } from '../../schemas/salesOrderSchema';

export interface OrderStatusBadgeProps {
  status: SalesOrderStatus;
}

export function OrderStatusBadge({ status }: OrderStatusBadgeProps) {
  return (
    <Badge variant={getOrderStatusBadgeVariant(status)} dot>
      {getSalesOrderStatusLabel(status)}
    </Badge>
  );
}
