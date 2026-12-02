import { describe, it, expect } from 'vitest';
import { getVisibleNavGroups, isNavItemVisible, NAV_GROUPS } from './navItems';
import type {
  ErpStage,
  PermissionScope,
  Role,
  RuntimeMode,
} from '../types/api';

const ALL_ITEMS = NAV_GROUPS.flatMap((group) => group.items);

const findItem = (label: string) => {
  const item = ALL_ITEMS.find((entry) => entry.label === label);
  if (!item) {
    throw new Error(`Missing nav item: ${label}`);
  }
  return item;
};

const overviewItem = findItem('Overview');
const branchEnrollmentItem = findItem('Branch Enrollment');
const branchesItem = findItem('Branches');
const employeesItem = findItem('Employees');
const salesOrdersItem = findItem('Sales Orders');
const salesInvoicesItem = findItem('Sales Invoices');
const salesReturnsItem = findItem('Sales Returns');

const ADMIN_SCOPES: readonly PermissionScope[] = [
  'user:admin',
  'inventory:read',
  'inventory:write',
  'sales:read',
  'sales:write',
];

const PHARMACIST_SCOPES: readonly PermissionScope[] = [
  'inventory:read',
  'inventory:write',
  'sales:read',
];

const CASHIER_SCOPES: readonly PermissionScope[] = [
  'inventory:read',
  'sales:read',
  'sales:write',
];

const getVisibleLabels = (
  roles: readonly Role[],
  scopes: readonly PermissionScope[],
  runtime: RuntimeMode | null,
  stage?: ErpStage | null
): string[] =>
  getVisibleNavGroups(NAV_GROUPS, { roles, scopes, runtime, stage }).flatMap(
    (group) => group.items.map((item) => item.label)
  );

describe('Navigation visibility', () => {
  it('shows an entry whose required scopes are empty', () => {
    expect(
      isNavItemVisible(overviewItem, {
        roles: ['Cashier'],
        scopes: CASHIER_SCOPES,
        runtime: 'Cloud',
      })
    ).toBe(true);
    expect(
      isNavItemVisible(branchesItem, {
        roles: ['Admin'],
        scopes: ['inventory:read'],
        runtime: 'Cloud',
      })
    ).toBe(true);
  });

  it('treats Branch Enrollment as Cloud-only across all Stage 1 roles', () => {
    for (const role of ['Admin', 'Pharmacist', 'Cashier'] as const) {
      expect(
        isNavItemVisible(branchEnrollmentItem, {
          roles: [role],
          scopes: [],
          runtime: 'Cloud',
        })
      ).toBe(true);
      expect(
        isNavItemVisible(branchEnrollmentItem, {
          roles: [role],
          scopes: ADMIN_SCOPES,
          runtime: 'BranchLocal',
        })
      ).toBe(false);
    }
  });

  it('hides an entry whose required scope is missing', () => {
    expect(
      isNavItemVisible(employeesItem, {
        roles: ['Admin'],
        scopes: ['inventory:read'],
        runtime: 'Cloud',
      })
    ).toBe(false);
  });

  it('hides an entry when the runtime is unknown', () => {
    expect(
      isNavItemVisible(overviewItem, {
        roles: ['Admin'],
        scopes: ADMIN_SCOPES,
        runtime: null,
      })
    ).toBe(false);
  });

  it('shows all Stage 1 Cloud items for Admin and hides only Cloud-only Branch Enrollment on BranchLocal', () => {
    expect(getVisibleLabels(['Admin'], ADMIN_SCOPES, 'Cloud')).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Branch Enrollment',
      'Branches',
      'Employees',
      'User Accounts',
    ]);

    expect(getVisibleLabels(['Admin'], ADMIN_SCOPES, 'BranchLocal')).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Branches',
      'Employees',
      'User Accounts',
    ]);
  });

  it('computes exact Stage 1 nav items for Pharmacist and Cashier across Cloud and BranchLocal', () => {
    expect(
      getVisibleLabels(['Pharmacist'], PHARMACIST_SCOPES, 'Cloud')
    ).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Branch Enrollment',
      'Branches',
    ]);
    expect(
      getVisibleLabels(['Pharmacist'], PHARMACIST_SCOPES, 'BranchLocal')
    ).toEqual(['Overview', 'Products', 'Inventory', 'Branches']);

    expect(getVisibleLabels(['Cashier'], CASHIER_SCOPES, 'Cloud')).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Branch Enrollment',
      'Branches',
    ]);
    expect(
      getVisibleLabels(['Cashier'], CASHIER_SCOPES, 'BranchLocal')
    ).toEqual(['Overview', 'Products', 'Inventory', 'Branches']);
  });

  it('keeps Organization & Identity for Branches and drops groups with no visible entry', () => {
    const pharmacistGroups = getVisibleNavGroups(NAV_GROUPS, {
      roles: ['Pharmacist'],
      scopes: PHARMACIST_SCOPES,
      runtime: 'BranchLocal',
    });

    expect(pharmacistGroups.map((group) => group.title)).toEqual([
      'Workspace',
      'Operations',
      'Organization & Identity',
    ]);

    const scopedOutGroups = getVisibleNavGroups(NAV_GROUPS, {
      roles: ['Cashier'],
      scopes: [],
      runtime: 'BranchLocal',
    });

    expect(scopedOutGroups.map((group) => group.title)).toEqual([
      'Workspace',
      'Organization & Identity',
    ]);
  });

  it('hides Stage 2 sales nav items when stage is omitted, null, or 1', () => {
    for (const item of [salesOrdersItem, salesInvoicesItem, salesReturnsItem]) {
      expect(
        isNavItemVisible(item, {
          roles: ['Admin'],
          scopes: ADMIN_SCOPES,
          runtime: 'Cloud',
        })
      ).toBe(false);
      expect(
        isNavItemVisible(item, {
          roles: ['Admin'],
          scopes: ADMIN_SCOPES,
          runtime: 'BranchLocal',
          stage: null,
        })
      ).toBe(false);
      expect(
        isNavItemVisible(item, {
          roles: ['Cashier'],
          scopes: CASHIER_SCOPES,
          runtime: 'BranchLocal',
          stage: 1,
        })
      ).toBe(false);
    }
  });

  it('shows Stage 2 sales nav items when stage is 2 with sales:read across roles and runtimes, and hides them without sales:read', () => {
    for (const runtime of ['Cloud', 'BranchLocal'] as const) {
      for (const role of ['Admin', 'Pharmacist', 'Cashier'] as const) {
        for (const item of [
          salesOrdersItem,
          salesInvoicesItem,
          salesReturnsItem,
        ]) {
          expect(
            isNavItemVisible(item, {
              roles: [role],
              scopes: ['sales:read'],
              runtime,
              stage: 2,
            })
          ).toBe(true);
          expect(
            isNavItemVisible(item, {
              roles: [role],
              scopes: ['inventory:read'],
              runtime,
              stage: 2,
            })
          ).toBe(false);
        }
      }
    }

    expect(getVisibleLabels(['Admin'], ADMIN_SCOPES, 'Cloud', 2)).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Sales Orders',
      'Sales Invoices',
      'Sales Returns',
      'Branch Enrollment',
      'Branches',
      'Employees',
      'User Accounts',
    ]);

    expect(
      getVisibleLabels(['Cashier'], CASHIER_SCOPES, 'BranchLocal', 2)
    ).toEqual([
      'Overview',
      'Products',
      'Inventory',
      'Sales Orders',
      'Sales Invoices',
      'Sales Returns',
      'Branches',
    ]);
  });
});
