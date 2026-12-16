import { describe, expect, it } from 'vitest';
import authTokenPairFixture from '@contracts/fixtures/auth-token-pair.json';
import branchFixture from '@contracts/fixtures/branch.json';
import currentUserContextFixture from '@contracts/fixtures/current-user-context.json';
import {
  BRANCH_SCOPES,
  ContractValidationError,
  ERP_RUNTIME_MODES,
  ERP_STAGES,
  ERROR_CODES,
  PERMISSION_SCOPES,
  STAGE1_PERMISSION_SCOPES,
  USER_ROLES,
  isBranchScope,
  isErpRuntimeMode,
  isErpStage,
  isErrorCode,
  isPermissionScope,
  isUserRole,
  normalizeAddress,
  normalizeApiErrorEnvelope,
  normalizeCanonicalCapabilities,
  normalizeCurrentUser,
  normalizeLoginResponse,
  requireNullableString,
} from './normalizers';

function expectInvalidResponse(fn: () => unknown, endpoint?: string): void {
  try {
    fn();
    expect.fail('Expected ContractValidationError to be thrown');
  } catch (error: unknown) {
    expect(error).toBeInstanceOf(ContractValidationError);
    if (error instanceof ContractValidationError) {
      expect(error.code).toBe('INVALID_RESPONSE');
      if (endpoint !== undefined) {
        expect(error.endpoint).toBe(endpoint);
      }
    }
  }
}

describe('Stage 1 enum predicates', () => {
  it('validates UserRole values', () => {
    for (const role of USER_ROLES) {
      expect(isUserRole(role)).toBe(true);
    }
    expect(isUserRole('Manager')).toBe(false);
    expect(isUserRole('')).toBe(false);
    expect(isUserRole(null)).toBe(false);
  });

  it('validates BranchScope values', () => {
    for (const scope of BRANCH_SCOPES) {
      expect(isBranchScope(scope)).toBe(true);
    }
    expect(isBranchScope('ORG')).toBe(false);
    expect(isBranchScope(undefined)).toBe(false);
  });

  it('validates ErpRuntimeMode values', () => {
    for (const mode of ERP_RUNTIME_MODES) {
      expect(isErpRuntimeMode(mode)).toBe(true);
    }
    expect(isErpRuntimeMode('Local')).toBe(false);
    expect(isErpRuntimeMode(0)).toBe(false);
  });

  it('validates PermissionScope closed vocabulary (Stage 1 + Stage 2 + Stage 3)', () => {
    expect(STAGE1_PERMISSION_SCOPES).toEqual([
      'user:admin',
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
    ]);
    expect(PERMISSION_SCOPES).toEqual([
      'user:admin',
      'inventory:read',
      'inventory:write',
      'sales:read',
      'sales:write',
      'return:read',
      'return:write',
      'sync:retry',
      'purchasing:read',
      'purchasing:write',
      'purchasing:admin',
    ]);
    for (const scope of PERMISSION_SCOPES) {
      expect(isPermissionScope(scope)).toBe(true);
    }
    expect(isPermissionScope('branch:admin')).toBe(false);
    expect(isPermissionScope('employee:admin')).toBe(false);
    expect(isPermissionScope('billing:write')).toBe(false);
    expect(isPermissionScope(123)).toBe(false);
  });

  it('validates ErrorCode closed vocabulary including SYNC_CURSOR_EXPIRED', () => {
    expect(ERROR_CODES).toContain('SYNC_CURSOR_EXPIRED');
    for (const code of ERROR_CODES) {
      expect(isErrorCode(code)).toBe(true);
    }
    expect(isErrorCode('SYNC_CURSOR_EXPIRED')).toBe(true);
    expect(isErrorCode('INTERNAL_ERROR')).toBe(false);
    expect(isErrorCode('GONE')).toBe(false);
    expect(isErrorCode(null)).toBe(false);
  });

  it('validates ErpStage values (1 | 2 | 3)', () => {
    expect(ERP_STAGES).toEqual([1, 2, 3]);
    expect(isErpStage(1)).toBe(true);
    expect(isErpStage(2)).toBe(true);
    expect(isErpStage(0)).toBe(false);
    expect(isErpStage(3)).toBe(true);
    expect(isErpStage(4)).toBe(false);
    expect(isErpStage('3')).toBe(false);
    expect(isErpStage(1.5)).toBe(false);
    expect(isErpStage('2')).toBe(false);
    expect(isErpStage(null)).toBe(false);
  });
});

describe('normalizeCurrentUser', () => {
  it('accepts valid Stage 1 CurrentUserDto payloads', () => {
    const admin = normalizeCurrentUser(currentUserContextFixture, '/auth/me');
    expect(admin.username).toBe('admin@medcare.test');
    expect(admin.role).toBe('Admin');
    expect(admin.branch_scope).toBe('ALL');
    expect(admin.branch_ids).toEqual([]);
    expect(admin.runtime_mode).toBe('Cloud');

    const pharmacist = normalizeCurrentUser(
      {
        ...currentUserContextFixture,
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
        branch_ids: ['11111111-2222-4111-8111-000000000001'],
        scopes: ['inventory:read', 'inventory:write', 'sales:read'],
        runtime_mode: 'BranchLocal',
      },
      '/auth/me'
    );
    expect(pharmacist.runtime_mode).toBe('BranchLocal');
    expect(pharmacist.branch_ids).toHaveLength(1);
  });

  it.each(['Admin', 'Pharmacist', 'Cashier'])(
    'preserves explicit transitional Stage 2 login and refresh grants for %s',
    (role) => {
      const scopes = [
        'inventory:read',
        'sales:read',
        'sales:write',
        'return:read',
        'return:write',
        ...(role === 'Admin'
          ? ['user:admin', 'sync:retry', 'purchasing:admin']
          : []),
        ...(role === 'Cashier'
          ? []
          : ['inventory:write', 'purchasing:read', 'purchasing:write']),
      ];
      const user = {
        ...currentUserContextFixture,
        role,
        scopes,
        branch_scope: role === 'Admin' ? 'ALL' : 'ASSIGNED',
        branch_ids: role === 'Admin' ? [] : [branchFixture.branch_id],
        runtime_mode: 'Cloud',
      };
      const caps = normalizeCanonicalCapabilities({
        stage: 2,
        runtime_mode: 'Cloud',
        supported_reads: [
          'products',
          'inventory',
          'sales',
          'orders',
          'returns',
        ],
        supported_writes: [
          'configuration.products',
          'configuration.reorder-rules',
        ],
      });
      for (const endpoint of ['/auth/login', '/auth/refresh']) {
        expect(
          normalizeLoginResponse({ ...authTokenPairFixture, user }, endpoint)
            .user.scopes
        ).toEqual(scopes);
        expect(caps.stage).toBe(2);
      }
    }
  );
  it('accepts valid Stage 2 CurrentUserDto and LoginResponse sessions with return and sync scopes', () => {
    const stage2CloudAdmin = normalizeCurrentUser(
      {
        ...currentUserContextFixture,
        role: 'Admin',
        branch_scope: 'ALL',
        branch_ids: [],
        scopes: [
          'user:admin',
          'inventory:read',
          'inventory:write',
          'sales:read',
          'sales:write',
          'return:read',
          'return:write',
          'sync:retry',
        ],
        runtime_mode: 'Cloud',
      },
      '/auth/me'
    );
    expect(stage2CloudAdmin.scopes).toContain('sync:retry');
    expect(stage2CloudAdmin.scopes).toContain('return:write');

    const stage2BranchPharmacist = normalizeCurrentUser(
      {
        ...currentUserContextFixture,
        role: 'Pharmacist',
        branch_scope: 'ASSIGNED',
        branch_ids: ['11111111-2222-4111-8111-000000000001'],
        scopes: [
          'inventory:read',
          'inventory:write',
          'sales:read',
          'return:read',
          'return:write',
        ],
        runtime_mode: 'BranchLocal',
      },
      '/auth/me'
    );
    expect(stage2BranchPharmacist.scopes).toEqual([
      'inventory:read',
      'inventory:write',
      'sales:read',
      'return:read',
      'return:write',
    ]);

    const stage2CashierLogin = normalizeLoginResponse(
      {
        ...authTokenPairFixture,
        user: {
          ...authTokenPairFixture.user,
          role: 'Cashier',
          branch_scope: 'ASSIGNED',
          branch_ids: ['11111111-2222-4111-8111-000000000001'],
          scopes: [
            'inventory:read',
            'sales:read',
            'sales:write',
            'return:read',
            'return:write',
          ],
          runtime_mode: 'BranchLocal',
        },
      },
      '/auth/login'
    );
    expect(stage2CashierLogin.user.role).toBe('Cashier');
    expect(stage2CashierLogin.user.runtime_mode).toBe('BranchLocal');
    expect(stage2CashierLogin.user.scopes).toContain('return:read');
    expect(stage2CashierLogin.user.scopes).toContain('return:write');
  });

  it('rejects non-objects, missing fields, and invalid enums with ContractValidationError', () => {
    expectInvalidResponse(
      () => normalizeCurrentUser(null, '/auth/me'),
      '/auth/me'
    );
    expectInvalidResponse(
      () => normalizeCurrentUser([], '/auth/me'),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, username: '   ' },
          '/auth/me'
        ),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, role: 'SuperAdmin' },
          '/auth/me'
        ),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, branch_scope: 'NONE' },
          '/auth/me'
        ),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, branch_ids: [''] },
          '/auth/me'
        ),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, scopes: ['branch:admin'] },
          '/auth/me'
        ),
      '/auth/me'
    );

    expectInvalidResponse(
      () =>
        normalizeCurrentUser(
          { ...currentUserContextFixture, runtime_mode: 'Hybrid' },
          '/auth/me'
        ),
      '/auth/me'
    );
  });
});

describe('normalizeLoginResponse', () => {
  it('accepts a valid Stage 1 LoginResponse payload', () => {
    const normalized = normalizeLoginResponse(
      authTokenPairFixture,
      '/auth/login'
    );
    expect(normalized.token_type).toBe('Bearer');
    expect(normalized.user.username).toBe('sarah.pharm@medcare.test');
    expect(normalized.user.role).toBe('Pharmacist');
    expect(normalized.issuer).toBe('PharmacyERP');
    expect(normalized.audience).toBe('PharmacyERP.Api');
  });

  it('rejects missing token fields or invalid nested user with INVALID_RESPONSE', () => {
    expectInvalidResponse(
      () => normalizeLoginResponse(null, '/auth/login'),
      '/auth/login'
    );
    expectInvalidResponse(
      () =>
        normalizeLoginResponse(
          { ...authTokenPairFixture, refresh_token: '' },
          '/auth/refresh'
        ),
      '/auth/refresh'
    );
    expectInvalidResponse(
      () =>
        normalizeLoginResponse(
          { ...authTokenPairFixture, key_id: undefined },
          '/auth/login'
        ),
      '/auth/login'
    );
    expectInvalidResponse(
      () =>
        normalizeLoginResponse(
          {
            ...authTokenPairFixture,
            user: { ...authTokenPairFixture.user, role: 'Unknown' },
          },
          '/auth/login'
        ),
      '/auth/login'
    );
  });
});

describe('normalizeApiErrorEnvelope', () => {
  it('accepts valid Stage 1 error envelopes and defaults omitted optional fields', () => {
    const full = normalizeApiErrorEnvelope({
      error: {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed.',
        details: [{ field: 'username', issue: 'Username is required.' }],
        trace_id: 'trace-123',
      },
    });
    expect(full).toEqual({
      error: {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed.',
        details: [{ field: 'username', issue: 'Username is required.' }],
        trace_id: 'trace-123',
      },
    });

    const minimal = normalizeApiErrorEnvelope({
      error: {
        code: 'INTERNAL_SERVER_ERROR',
        message: 'Unexpected error.',
      },
    });
    expect(minimal).toEqual({
      error: {
        code: 'INTERNAL_SERVER_ERROR',
        message: 'Unexpected error.',
        details: [],
        trace_id: '',
      },
    });

    const syncCursorExpired = normalizeApiErrorEnvelope({
      error: {
        code: 'SYNC_CURSOR_EXPIRED',
        message: 'Pull cursor has expired beyond retention floor.',
        details: [{ field: 'since_cursor', issue: 'Cursor expired.' }],
        trace_id: 'trace-sync-409',
      },
    });
    expect(syncCursorExpired).toEqual({
      error: {
        code: 'SYNC_CURSOR_EXPIRED',
        message: 'Pull cursor has expired beyond retention floor.',
        details: [{ field: 'since_cursor', issue: 'Cursor expired.' }],
        trace_id: 'trace-sync-409',
      },
    });
  });

  it('returns null for non-envelope or malformed payloads', () => {
    expect(normalizeApiErrorEnvelope(null)).toBeNull();
    expect(normalizeApiErrorEnvelope('html')).toBeNull();
    expect(normalizeApiErrorEnvelope({ error: null })).toBeNull();
    expect(
      normalizeApiErrorEnvelope({
        error: { code: 'UNKNOWN_CODE', message: 'Bad' },
      })
    ).toBeNull();
    expect(
      normalizeApiErrorEnvelope({
        error: { code: 'UNAUTHORIZED', message: '   ' },
      })
    ).toBeNull();
    expect(
      normalizeApiErrorEnvelope({
        error: { code: 'UNAUTHORIZED', message: 'Denied', trace_id: 42 },
      })
    ).toBeNull();
    expect(
      normalizeApiErrorEnvelope({
        error: {
          code: 'VALIDATION_ERROR',
          message: 'Bad',
          details: 'not-an-array',
        },
      })
    ).toBeNull();
    expect(
      normalizeApiErrorEnvelope({
        error: {
          code: 'VALIDATION_ERROR',
          message: 'Bad',
          details: [{ field: 'x', issue: 123 }],
        },
      })
    ).toBeNull();
  });
});

describe('requireNullableString', () => {
  it('accepts strings and explicit null, rejects missing/undefined by default, and supports allowUndefined: true', () => {
    expect(requireNullableString({ note: 'Dispensed' }, 'note', '/txns')).toBe(
      'Dispensed'
    );
    expect(requireNullableString({ note: '' }, 'note', '/txns')).toBe('');
    expect(requireNullableString({ note: null }, 'note', '/txns')).toBeNull();

    expectInvalidResponse(
      () => requireNullableString({}, 'note', '/txns'),
      '/txns'
    );
    expectInvalidResponse(
      () => requireNullableString({ note: undefined }, 'note', '/txns'),
      '/txns'
    );

    expect(
      requireNullableString({}, 'note', '/txns', { allowUndefined: true })
    ).toBeNull();
    expect(
      requireNullableString({ note: undefined }, 'note', '/txns', {
        allowUndefined: true,
      })
    ).toBeNull();
  });
});

describe('normalizeAddress', () => {
  it('normalizes required and explicit null address fields', () => {
    const address = normalizeAddress(branchFixture.address, '/branches');
    expect(address).toEqual({
      line1: '24 Talaat Harb Street',
      line2: 'Ground Floor',
      city: 'Cairo',
      region: 'Downtown',
      postal_code: '11511',
      country_code: 'EG',
    });

    const explicitNulls = normalizeAddress({
      line1: '10 Nile Corniche',
      line2: null,
      city: 'Giza',
      region: null,
      postal_code: null,
      country_code: 'EG',
    });
    expect(explicitNulls).toEqual({
      line1: '10 Nile Corniche',
      line2: null,
      city: 'Giza',
      region: null,
      postal_code: null,
      country_code: 'EG',
    });
  });

  it('rejects missing nullable keys or malformed addresses with ContractValidationError', () => {
    expectInvalidResponse(
      () => normalizeAddress(null, '/branches'),
      '/branches'
    );
    expectInvalidResponse(
      () =>
        normalizeAddress(
          {
            line1: '10 Nile Corniche',
            city: 'Giza',
            country_code: 'EG',
          },
          '/branches'
        ),
      '/branches'
    );
    expectInvalidResponse(
      () =>
        normalizeAddress(
          {
            line1: '',
            line2: null,
            city: 'Cairo',
            region: null,
            postal_code: null,
            country_code: 'EG',
          },
          '/branches'
        ),
      '/branches'
    );
    expectInvalidResponse(
      () =>
        normalizeAddress(
          {
            line1: '24 Main St',
            line2: 123,
            city: 'Cairo',
            region: null,
            postal_code: null,
            country_code: 'EG',
          },
          '/branches'
        ),
      '/branches'
    );
  });
});

describe('normalizeCanonicalCapabilities', () => {
  it('accepts numeric stage 3 with open capability names, rejecting invalid stage types', () => {
    const response = {
      stage: 3,
      runtime_mode: 'Cloud',
      supported_reads: ['products', 'future.reader'],
      supported_writes: ['configuration.reorder-rules'],
    };
    expect(normalizeCanonicalCapabilities(response)).toEqual(response);
    expect(() =>
      normalizeCanonicalCapabilities({ ...response, stage: 4 })
    ).toThrow('must be 1, 2, or 3');
    expect(() =>
      normalizeCanonicalCapabilities({ ...response, stage: '3' })
    ).toThrow();
  });
  it('accepts Stage 1 and Stage 2 capabilities across Cloud and BranchLocal', () => {
    const stage1Cloud = normalizeCanonicalCapabilities(
      {
        stage: 1,
        runtime_mode: 'Cloud',
        supported_reads: ['canonical.products', 'canonical.inventory'],
        supported_writes: [
          'canonical.configuration.products',
          'canonical.configuration.reorder_rules',
        ],
      },
      '/canonical/capabilities'
    );
    expect(stage1Cloud).toEqual({
      stage: 1,
      runtime_mode: 'Cloud',
      supported_reads: ['canonical.products', 'canonical.inventory'],
      supported_writes: [
        'canonical.configuration.products',
        'canonical.configuration.reorder_rules',
      ],
    });

    const stage2Cloud = normalizeCanonicalCapabilities(
      {
        stage: 2,
        runtime_mode: 'Cloud',
        supported_reads: [
          'canonical.products',
          'canonical.inventory',
          'canonical.sales',
          'canonical.orders',
          'canonical.returns',
        ],
        supported_writes: [
          'canonical.configuration.products',
          'canonical.configuration.reorder_rules',
        ],
      },
      '/canonical/capabilities'
    );
    expect(stage2Cloud.stage).toBe(2);
    expect(stage2Cloud.runtime_mode).toBe('Cloud');
    expect(stage2Cloud.supported_reads).toHaveLength(5);
    expect(stage2Cloud.supported_writes).toHaveLength(2);

    const stage2BranchLocal = normalizeCanonicalCapabilities(
      {
        stage: 2,
        runtime_mode: 'BranchLocal',
        supported_reads: [],
        supported_writes: [],
      },
      '/canonical/capabilities'
    );
    expect(stage2BranchLocal).toEqual({
      stage: 2,
      runtime_mode: 'BranchLocal',
      supported_reads: [],
      supported_writes: [],
    });
  });

  it('rejects malformed capabilities payloads with ContractValidationError', () => {
    const endpoint = '/canonical/capabilities';

    expectInvalidResponse(
      () => normalizeCanonicalCapabilities(null, endpoint),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: 0,
            runtime_mode: 'Cloud',
            supported_reads: [],
            supported_writes: [],
          },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: 4,
            runtime_mode: 'Cloud',
            supported_reads: [],
            supported_writes: [],
          },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: '2',
            runtime_mode: 'Cloud',
            supported_reads: [],
            supported_writes: [],
          },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: 2,
            runtime_mode: 'Edge',
            supported_reads: [],
            supported_writes: [],
          },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: 2,
            runtime_mode: 'Cloud',
            supported_reads: [''],
            supported_writes: [],
          },
          endpoint
        ),
      endpoint
    );
    expectInvalidResponse(
      () =>
        normalizeCanonicalCapabilities(
          {
            stage: 2,
            runtime_mode: 'Cloud',
            supported_reads: [],
            supported_writes: [42],
          },
          endpoint
        ),
      endpoint
    );
  });
});
