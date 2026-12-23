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
    <div className="flex flex-wrap items-center gap-2">
      {isBranchLocal && canReadSales ? (
        <Link
          to={salesOrdersPath}
          className={buttonVariants({ variant: 'primary', size: 'sm' })}
        >
          <ShoppingCart
            className="h-3.5 w-3.5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Open POS
        </Link>
      ) : null}
      {isBranchLocal && canWriteInventory ? (
        <Link
          to={`${inventoryPath}?tab=adjustments`}
          className={buttonVariants({ variant: 'secondary', size: 'sm' })}
        >
          <Boxes
            className="h-3.5 w-3.5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Add Stock
        </Link>
      ) : null}
      {!isBranchLocal && isAdmin && canWriteInventory ? (
        <Link
          to={`${productsPath}?action=create`}
          className={buttonVariants({ variant: 'primary', size: 'sm' })}
        >
          <Plus className="h-3.5 w-3.5" strokeWidth={1.75} aria-hidden="true" />
          Add Medicine
        </Link>
      ) : null}
      {!isBranchLocal && canReadInventory ? (
        <Link
          to={inventoryPath}
          className={buttonVariants({
            variant: isAdmin && canWriteInventory ? 'secondary' : 'primary',
            size: 'sm',
          })}
        >
          <Package
            className="h-3.5 w-3.5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          View Stock
        </Link>
      ) : null}
      <Button
        size="sm"
        variant="secondary"
        isLoading={isRefreshing}
        disabled={isPending}
        leadingIcon={
          <RefreshCw
            className="h-3.5 w-3.5"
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
