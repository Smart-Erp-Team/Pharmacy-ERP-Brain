/**
 * Pharmacy ERP — Navigation Model
 *
 * The sidebar entries and the rules that decide who may see them:
 * - roles   → who the user is (Admin | Pharmacist | Cashier)
 * - scopes  → what the user may do (the contract's scope vocabulary)
 * - runtime → the deployment the session belongs to (contracts/FRONTEND.md §2)
 *
 * The model is data only, so the shell and the router gate on the same source.
 */

import {
  type LucideIcon,
  LayoutDashboard,
  Package,
  Boxes,
  ShoppingCart,
  Receipt,
  RotateCcw,
  Building2,
  Users,
  ShieldCheck,
} from 'lucide-react';
import { PATHS } from '../routes/paths';
import { hasAllPermissions, hasAnyRole } from '../lib/auth/permissions';
import type {
  ErpStage,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../types/api';

const ALL_ROLES: readonly Role[] = ['Admin', 'Pharmacist', 'Cashier'];
const BOTH_RUNTIMES: readonly RuntimeMode[] = ['Cloud', 'BranchLocal'];
const CLOUD_ONLY: readonly RuntimeMode[] = ['Cloud'];
const LOCAL_ONLY: readonly RuntimeMode[] = ['BranchLocal'];

export interface NavItem {
  icon: LucideIcon;
  label: string;
  path: string;
  roles: readonly Role[];
  runtimes: readonly RuntimeMode[];
  scopes: readonly PermissionScope[];
  minStage?: ErpStage;
  visibleWhen?: (context: NavContext) => boolean;
}

export interface NavGroup {
  title: string;
  items: readonly NavItem[];
}

export const NAV_GROUPS: readonly NavGroup[] = [
  {
    title: 'Main',
    items: [
      {
        label: 'Home',
        icon: LayoutDashboard,
        path: PATHS.HOME,
        roles: ALL_ROLES,
        runtimes: BOTH_RUNTIMES,
        scopes: [],
        visibleWhen: (context) =>
          context.runtime === 'Cloud' || hasAnyRole(context.roles, ['Admin']),
      },
    ],
  },
  {
    title: 'Sales',
    items: [
      {
        label: 'POS',
        icon: ShoppingCart,
        path: PATHS.SALES_ORDERS,
        roles: ALL_ROLES,
        runtimes: LOCAL_ONLY,
        scopes: ['sales:read'],
        minStage: 2,
      },
      {
        label: 'Sales Invoices',
        icon: Receipt,
        path: PATHS.SALES_INVOICES,
        roles: ALL_ROLES,
        runtimes: BOTH_RUNTIMES,
        scopes: ['sales:read'],
        minStage: 2,
      },
      {
        label: 'Sales Returns',
        icon: RotateCcw,
        path: PATHS.SALES_RETURNS,
        roles: ALL_ROLES,
        runtimes: BOTH_RUNTIMES,
        scopes: ['sales:read'],
        minStage: 2,
      },
    ],
  },
  {
    title: 'Stock & Catalog',
    items: [
      {
        label: 'Stock',
        icon: Boxes,
        path: PATHS.INVENTORY,
        roles: ALL_ROLES,
        runtimes: BOTH_RUNTIMES,
        scopes: ['inventory:read'],
      },
      {
        label: 'Medicines',
        icon: Package,
        path: PATHS.PRODUCTS,
        roles: ALL_ROLES,
        runtimes: BOTH_RUNTIMES,
        scopes: ['inventory:read'],
        visibleWhen: (context) =>
          context.runtime === 'Cloud' ||
          hasAnyRole(context.roles, ['Admin', 'Pharmacist']),
      },
    ],
  },
  {
    title: 'Management',
    items: [
      {
        label: 'Branches',
        icon: Building2,
        path: PATHS.BRANCHES,
        roles: ['Admin'],
        runtimes: CLOUD_ONLY,
        scopes: [],
      },
      {
        label: 'Employees',
        icon: Users,
        path: PATHS.EMPLOYEES,
        roles: ['Admin'],
        runtimes: CLOUD_ONLY,
        scopes: ['user:admin'],
      },
      {
        label: 'User Accounts',
        icon: ShieldCheck,
        path: PATHS.USERS,
        roles: ['Admin'],
        runtimes: CLOUD_ONLY,
        scopes: ['user:admin'],
      },
    ],
  },
];

export interface NavContext {
  roles: readonly Role[];
  scopes: readonly PermissionScope[];
  runtime: RuntimeMode | null;
  stage?: ErpStage | null;
}

/**
 * A navigation entry is visible when the session may open it: the runtime owns
 * the route, the server stage satisfies any `minStage` requirement, the user
 * holds one of the roles, and the scopes cover it.
 * An unknown runtime hides the entry, exactly like the RuntimeGate does.
 */
export const isNavItemVisible = (
  item: NavItem,
  context: NavContext
): boolean => {
  if (!context.runtime) {
    return false;
  }

  if (item.minStage !== undefined) {
    if (
      context.stage === undefined ||
      context.stage === null ||
      context.stage < item.minStage
    ) {
      return false;
    }
  }

  if (!item.runtimes.includes(context.runtime)) {
    return false;
  }

  if (!hasAnyRole(context.roles, item.roles)) {
    return false;
  }

  if (!hasAllPermissions(context.scopes, item.scopes)) {
    return false;
  }

  return item.visibleWhen ? item.visibleWhen(context) : true;
};

/**
 * Keeps only the groups that still have an entry the user may open.
 */
export const getVisibleNavGroups = (
  groups: readonly NavGroup[],
  context: NavContext
): NavGroup[] =>
  groups
    .map((group) => ({
      title: group.title,
      items: group.items.filter((item) => isNavItemVisible(item, context)),
    }))
    .filter((group) => group.items.length > 0);
