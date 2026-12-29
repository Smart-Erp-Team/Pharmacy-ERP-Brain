import { Boxes, Package, Plus, RefreshCw, ShoppingCart } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import type { RuntimeMode } from '../../../types/api';

export interface DashboardQuickActionsProps {
  readonly runtime: RuntimeMode | null;
  readonly isAdmin: boolean;
  readonly canReadSales: boolean;
  readonly canReadInventory: boolean;
  readonly canWriteInventory: boolean;
  readonly salesOrdersPath: string;
  readonly inventoryPath: string;
  readonly productsPath: string;
  readonly isRefreshing: boolean;
  readonly isPending: boolean;
  readonly onRefresh: () => void;
}

/**
 * Role/runtime-aware Dashboard Quick Actions rendered beside `Refresh`.
 * Compact `whitespace-nowrap` layout prevents crowding on 1280–1366px viewports.
 */
export function DashboardQuickActions({
  runtime,
  isAdmin,
  canReadSales,
  canReadInventory,
  canWriteInventory,
  salesOrdersPath,
  inventoryPath,
  productsPath,
  isRefreshing,
  isPending,
  onRefresh,
}: DashboardQuickActionsProps) {
  const isBranchLocal = runtime === 'BranchLocal';

  return (
    <div className="flex shrink-0 flex-wrap items-center justify-end gap-2 sm:flex-nowrap">
      {isBranchLocal && canReadSales ? (
        <Link
          to={salesOrdersPath}
          className={buttonVariants({
            variant: 'primary',
            size: 'sm',
            className: 'whitespace-nowrap',
          })}
        >
          <ShoppingCart
            className="h-3.5 w-3.5 shrink-0"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Open POS
        </Link>
      ) : null}
      {isBranchLocal && canWriteInventory ? (
        <Link
          to={`${inventoryPath}?tab=adjustments`}
          className={buttonVariants({
            variant: 'secondary',
            size: 'sm',
            className: 'whitespace-nowrap',
          })}
        >
          <Boxes
            className="h-3.5 w-3.5 shrink-0"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Add Stock
        </Link>
      ) : null}
      {!isBranchLocal && isAdmin && canWriteInventory ? (
        <Link
          to={`${productsPath}?action=create`}
          className={buttonVariants({
            variant: 'primary',
            size: 'sm',
            className: 'whitespace-nowrap',
          })}
        >
          <Plus
            className="h-3.5 w-3.5 shrink-0"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Add Medicine
        </Link>
      ) : null}
      {!isBranchLocal && canReadInventory ? (
        <Link
          to={inventoryPath}
          className={buttonVariants({
            variant: isAdmin && canWriteInventory ? 'secondary' : 'primary',
            size: 'sm',
            className: 'whitespace-nowrap',
          })}
        >
          <Package
            className="h-3.5 w-3.5 shrink-0"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          View Stock
        </Link>
      ) : null}
      <Button
        size="sm"
        variant="secondary"
        className="whitespace-nowrap"
        isLoading={isRefreshing}
        disabled={isPending}
        leadingIcon={
          <RefreshCw
            className="h-3.5 w-3.5 shrink-0"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        }
        onClick={onRefresh}
      >
        Refresh
      </Button>
    </div>
  );
}
