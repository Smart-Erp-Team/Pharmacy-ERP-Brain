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

const homeItem = findItem('Home');
const aiItem = findItem('AI Insights');
const posItem = findItem('POS');
const teamItem = findItem('Team & Branches');
const auditItem = findItem('Audit & Settings');
const salesAndReturnsItem = findItem('Sales & Returns');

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
  it('keeps domain groups ordered and unrelated grants cannot unlock sales or identity', () => {
    expect(NAV_GROUPS.map((g) => g.title)).toEqual([
      'Main',
      'Sales',
      'Stock & Catalog',
      'Management',
    ]);
    expect(new Set(ALL_ITEMS.map((item) => item.icon)).size).toBe(8);
    for (const stage of [2, 3] as const) {
      expect(
        getVisibleLabels(
          ['Admin'],
          ['purchasing:read', 'purchasing:write', 'purchasing:admin'],
          'Cloud',
          stage
        )
      ).toEqual(['Home']);
      expect(
        getVisibleLabels(
          ['Cashier'],
          ['purchasing:read', 'purchasing:write', 'purchasing:admin'],
          'BranchLocal',
          stage
        )
      ).toEqual([]);
    }
  });

  it('enforces the exact Role x Runtime sidebar matrix at Stage 2', () => {
    expect(
      getVisibleLabels(['Cashier'], CASHIER_SCOPES, 'BranchLocal', 2)
    ).toEqual(['POS', 'Sales & Returns', 'Stock']);

    expect(
      getVisibleLabels(['Pharmacist'], PHARMACIST_SCOPES, 'BranchLocal', 2)
    ).toEqual(['POS', 'Sales & Returns', 'Stock', 'Medicines']);

    expect(getVisibleLabels(['Admin'], ADMIN_SCOPES, 'BranchLocal', 2)).toEqual(
      ['Home', 'POS', 'Sales & Returns', 'Stock', 'Medicines']
    );

    expect(getVisibleLabels(['Cashier'], CASHIER_SCOPES, 'Cloud', 2)).toEqual([
      'Home',
      'Sales & Returns',
      'Stock',
      'Medicines',
    ]);

    expect(
      getVisibleLabels(['Pharmacist'], PHARMACIST_SCOPES, 'Cloud', 2)
    ).toEqual([
      'Home',
      'AI Insights',
      'Sales & Returns',
      'Stock',
      'Medicines',
      'Audit & Settings',
    ]);

    expect(getVisibleLabels(['Admin'], ADMIN_SCOPES, 'Cloud', 2)).toEqual([
      'Home',
      'AI Insights',
      'Sales & Returns',
      'Stock',
      'Medicines',
      'Team & Branches',
      'Audit & Settings',
    ]);

    expect(
      isNavItemVisible(aiItem, {
        roles: ['Cashier'],
        scopes: CASHIER_SCOPES,
        runtime: 'Cloud',
        stage: 2,
      })
    ).toBe(false);
    expect(
      isNavItemVisible(aiItem, {
        roles: ['Admin'],
        scopes: ADMIN_SCOPES,
        runtime: 'BranchLocal',
        stage: 2,
      })
    ).toBe(false);
  });

  it('omits Branch Enrollment from authenticated Sidebar NAV_GROUPS', () => {
    expect(ALL_ITEMS.some((entry) => entry.label === 'Branch Enrollment')).toBe(
      false
    );
  });

  it('hides entries when required scope is missing or runtime is unknown', () => {
    expect(
      isNavItemVisible(teamItem, {
        roles: ['Admin'],
        scopes: ['inventory:read'],
        runtime: 'Cloud',
      })
    ).toBe(false);
    expect(
      isNavItemVisible(homeItem, {
        roles: ['Admin'],
        scopes: ADMIN_SCOPES,
        runtime: null,
      })
    ).toBe(false);
    expect(
      isNavItemVisible(auditItem, {
        roles: ['Cashier'],
        scopes: CASHIER_SCOPES,
        runtime: 'Cloud',
      })
    ).toBe(false);
  });

  it('hides Stage 2 sales nav items when stage is omitted, null, or 1', () => {
    for (const item of [posItem, salesAndReturnsItem]) {
      expect(
        isNavItemVisible(item, {
          roles: ['Admin'],
          scopes: ADMIN_SCOPES,
          runtime: 'BranchLocal',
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

  it('shows POS only on BranchLocal and drops empty groups', () => {
    expect(
      isNavItemVisible(posItem, {
        roles: ['Admin'],
        scopes: ADMIN_SCOPES,
        runtime: 'Cloud',
        stage: 2,
      })
    ).toBe(false);
    expect(
      isNavItemVisible(posItem, {
        roles: ['Cashier'],
        scopes: CASHIER_SCOPES,
        runtime: 'BranchLocal',
        stage: 2,
      })
    ).toBe(true);

    const pharmacistLocalGroups = getVisibleNavGroups(NAV_GROUPS, {
      roles: ['Pharmacist'],
      scopes: PHARMACIST_SCOPES,
      runtime: 'BranchLocal',
      stage: 1,
    });
    expect(pharmacistLocalGroups.map((group) => group.title)).toEqual([
      'Stock & Catalog',
    ]);
  });
});
