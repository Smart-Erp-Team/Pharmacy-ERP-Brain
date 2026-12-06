import { Badge } from '../../../../components/ui/Badge';
import type { SalesOrderStatus } from '../../../../types/api';
import { getOrderStatusBadgeVariant } from '../../schemas/salesOrderSchema';

export interface OrderStatusBadgeProps {
  status: SalesOrderStatus;
}

const STATUS_LABELS: Record<SalesOrderStatus, string> = {
  DRAFT: 'Draft',
  COMPLETED: 'Completed',
  CANCELLED: 'Cancelled',
};

export function OrderStatusBadge({ status }: OrderStatusBadgeProps) {
  return (
    <Badge variant={getOrderStatusBadgeVariant(status)} dot>
      {STATUS_LABELS[status]}
    </Badge>
  );
}
