/** @vitest-environment jsdom */
import {
  afterAll,
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { setupServer } from 'msw/node';
import { http, HttpResponse } from 'msw';
import { cleanup, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { handlers } from '../../../mocks/handlers';
import {
  MOCK_BRANCH_IDS,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import {
  INITIAL_EMPLOYEES,
  resetMockEmployees,
} from '../../../mocks/employeeHandlers';
import {
  INITIAL_USERS,
  ORGANIZATION_ID,
  resetMockUsers,
} from '../../../mocks/userHandlers';
import { useAuthStore } from '../../../stores/authStore';
import { renderWithProviders } from '../../../test/renderWithProviders';
import type { CurrentUser, PagedResult, User } from '../../../types/api';
import { UsersPage } from './UsersPage';

const MED_DT_ID = MOCK_BRANCH_IDS.DOWNTOWN;
const MED_ALX_ID = MOCK_BRANCH_IDS.ALEXANDRIA;
const KARIM_EMPLOYEE_ID = '11111111-3333-4111-8111-000000000003';
const ADMIN_USER_ID = '11111111-4444-4111-8111-000000000001';
const OTHER_ADMIN_USER_ID = '11111111-4444-4111-8111-000000000099';

const SELF_ADMIN_CONTEXT: CurrentUser = {
  user_id: ADMIN_USER_ID,
  employee_id: '11111111-3333-4111-8111-000000000001',
  organization_id: ORGANIZATION_ID,
  username: 'admin@medcare.test',
  role: 'Admin',
  branch_scope: 'ALL',
  branch_ids: [],
  scopes: [
    'user:admin',
    'inventory:read',
    'inventory:write',
    'sales:read',
    'sales:write',
  ],
  runtime_mode: 'Cloud',
};

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function makePagedUsers(
  items: readonly User[],
  overrides: Partial<PagedResult<User>> = {}
): PagedResult<User> {
  return {
    items: [...items],
    page: overrides.page ?? 1,
    page_size: overrides.page_size ?? 25,
    total_count: overrides.total_count ?? items.length,
    next_cursor:
      overrides.next_cursor !== undefined ? overrides.next_cursor : null,
  };
}

function setSignedInUser(currentUser: CurrentUser | null) {
  useAuthStore.setState({
    currentUser,
    organizationCode: currentUser ? 'MEDCARE' : null,
    activeBranchId: null,
    isAuthenticated: currentUser !== null,
    isInitializing: false,
  });
}

const server = setupServer(...handlers);

beforeAll(() => server.listen());
beforeEach(() => {
  resetMockBranches();
  resetMockEmployees();
  resetMockUsers();
  setSignedInUser(SELF_ADMIN_CONTEXT);
});
afterEach(() => {
  server.events.removeAllListeners();
  server.resetHandlers();
  setSignedInUser(null);
  cleanup();
  vi.restoreAllMocks();
});
afterAll(() => server.close());

describe('UsersPage', () => {
  it('shows loading state, renders active MEDCARE users with employee info, resolved branch_code access, locked badge on ph.mona@medcare.test, self-toggle lock on admin@medcare.test, and no delete button', async () => {
    let resolveUsers: (() => void) | undefined;
    const usersGate = new Promise<void>((resolve) => {
      resolveUsers = resolve;
    });

    server.use(
      http.get('*/api/v1/users', async () => {
        await usersGate;
        return HttpResponse.json(
          makePagedUsers([INITIAL_USERS[0], INITIAL_USERS[1]])
        );
      })
    );

    renderWithProviders(<UsersPage />);

    expect(
      screen.queryByRole('status', { name: 'Loading user accounts' })
    ).toBeNull();
    expect(screen.queryByText(/No user accounts/i)).toBeNull();
    expect(screen.queryByText(/Showing /)).toBeNull();

    const loadingRegion = await screen.findByRole('status', {
      name: 'Loading user accounts',
    });
    expect(loadingRegion.getAttribute('aria-busy')).toBe('true');

    resolveUsers?.();

    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    expect(screen.getByText('ph.mona@medcare.test')).toBeDefined();
    expect(screen.queryByText('cashier.salma@medcare.test')).toBeNull();

    expect(await screen.findByText('Omar Khaled')).toBeDefined();
    expect(screen.getByText('EMP-001')).toBeDefined();
    expect(screen.getByText('Mona Adel')).toBeDefined();
    expect(screen.getByText('EMP-002')).toBeDefined();

    const adminRow = screen.getByText('admin@medcare.test').closest('tr');
    const monaRow = screen.getByText('ph.mona@medcare.test').closest('tr');
    if (!adminRow || !monaRow) {
      throw new Error('Expected admin and mona rows');
    }

    // Branch access resolved from user.branch_ids & branch.branch_code
    expect(
      within(adminRow).getAllByText('All branches').length
    ).toBeGreaterThanOrEqual(1);
    await waitFor(() => {
      expect(within(monaRow).getByText('MED-DT')).toBeDefined();
    });

    // Lockout badge only on ph.mona@medcare.test
    expect(within(monaRow).getByText('Temporarily locked')).toBeDefined();
    expect(within(monaRow).getByText('Failed login attempts')).toBeDefined();
    expect(within(adminRow).queryByText('Temporarily locked')).toBeNull();

    // Self Deactivate button disabled on admin@medcare.test, enabled on ph.mona@medcare.test (no inline toggles)
    expect(
      screen.queryByRole('switch', { name: /Toggle status for/i })
    ).toBeNull();
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Deactivate' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(monaRow)
        .getByRole('button', { name: 'Deactivate' })
        .hasAttribute('disabled')
    ).toBe(false);

    expect(screen.queryByRole('button', { name: /delete/i })).toBeNull();
  });

  it('supports server-side role, branch_id, and include_inactive filters, client-side search without sending search param, and PagedResult pagination with filter page reset', async () => {
    const user = userEvent.setup();
    const seenUrls: URL[] = [];

    server.events.on('request:start', ({ request }) => {
      const url = new URL(request.url);
      if (url.pathname.endsWith('/api/v1/users')) {
        seenUrls.push(url);
      }
    });

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    await screen.findByText('Mona Adel');

    // Client-side search debounces (300ms) and filters loaded page without sending `search` query param
    const searchInput = screen.getByLabelText('Search users');
    await user.type(searchInput, 'Mona Adel');
    await waitFor(() => {
      expect(screen.queryByText('admin@medcare.test')).toBeNull();
    });
    expect(screen.getByText('ph.mona@medcare.test')).toBeDefined();
    expect(seenUrls.every((u) => !u.searchParams.has('search'))).toBe(true);

    await user.clear(searchInput);
    await user.type(searchInput, 'EMP-001');
    await waitFor(() => {
      expect(screen.queryByText('ph.mona@medcare.test')).toBeNull();
    });
    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    await user.clear(searchInput);

    // Server-side include_inactive filter reveals cashier.salma@medcare.test assigned to MED-ALX
    await user.click(
      within(
        screen.getByRole('group', { name: 'Account status filter' })
      ).getByRole('button', { name: 'All' })
    );
    const salmaCell = await screen.findByText('cashier.salma@medcare.test');
    const salmaRow = salmaCell.closest('tr');
    if (!salmaRow) {
      throw new Error('Expected cashier.salma@medcare.test row');
    }
    expect(within(salmaRow).getByText('Salma Nabil')).toBeDefined();
    expect(within(salmaRow).getByText('EMP-004')).toBeDefined();
    expect(within(salmaRow).getByText('MED-ALX')).toBeDefined();
    expect(within(salmaRow).getByText('Inactive')).toBeDefined();

    // Server-side branch_id filter (`MED-ALX`) returns ALL-scope admin + MED-ALX cashier, excluding MED-DT pharmacist
    const branchSelect = screen.getByLabelText('Branch filter');
    await waitFor(() => {
      expect(
        within(branchSelect).getByRole('option', { name: /MED-ALX/i })
      ).toBeDefined();
    });
    await user.selectOptions(branchSelect, MED_ALX_ID);
    await waitFor(() => {
      expect(screen.queryByText('ph.mona@medcare.test')).toBeNull();
    });
    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(screen.getByText('cashier.salma@medcare.test')).toBeDefined();

    // Server-side role filter (`Cashier`) narrows to cashier.salma@medcare.test
    await user.selectOptions(screen.getByLabelText('Role filter'), 'Cashier');
    await waitFor(() => {
      expect(screen.queryByText('admin@medcare.test')).toBeNull();
    });
    expect(screen.getByText('cashier.salma@medcare.test')).toBeDefined();

    // Clear filters resets role, branch_id, statusFilter ('active'), and searchTerm
    await user.selectOptions(
      screen.getByLabelText('Role filter'),
      'Pharmacist'
    );
    expect(
      await screen.findByText('No user accounts match your filters')
    ).toBeDefined();
    const resetButtons = screen.getAllByRole('button', {
      name: 'Clear filters',
    });
    expect(resetButtons).toHaveLength(2);
    await user.click(resetButtons[0]);
    expect(await screen.findByText('ph.mona@medcare.test')).toBeDefined();
    expect(screen.queryByText('cashier.salma@medcare.test')).toBeNull();

    // Multi-page PagedResult navigation + filter change resets page to 1
    const requestedPages: number[] = [];
    server.use(
      http.get('*/api/v1/users', ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? '1');
        const role = url.searchParams.get('role');
        requestedPages.push(page);

        if (role === 'Pharmacist') {
          return HttpResponse.json(
            makePagedUsers([INITIAL_USERS[1]], {
              page,
              page_size: 1,
              total_count: 1,
              next_cursor: null,
            })
          );
        }

        if (page === 2) {
          return HttpResponse.json(
            makePagedUsers([INITIAL_USERS[1]], {
              page: 2,
              page_size: 1,
              total_count: 2,
              next_cursor: null,
            })
          );
        }

        return HttpResponse.json(
          makePagedUsers([INITIAL_USERS[0]], {
            page: 1,
            page_size: 1,
            total_count: 2,
            next_cursor: '2',
          })
        );
      })
    );

    // Trigger refetch onto paginated handler via Status filter segment -> All
    await user.click(
      within(
        screen.getByRole('group', { name: 'Account status filter' })
      ).getByRole('button', { name: 'All' })
    );
    await screen.findByText('Showing 1–1 of 2');
    await user.click(screen.getByRole('button', { name: 'Next page' }));
    expect(await screen.findByText('Showing 2–2 of 2')).toBeDefined();
    expect(screen.getByText('Page 2')).toBeDefined();

    // Changing role filter while on Page 2 resets page back to 1
    await user.selectOptions(
      screen.getByLabelText('Role filter'),
      'Pharmacist'
    );
    expect(await screen.findByText('Showing 1–1 of 1')).toBeDefined();
    expect(screen.getByText('Page 1')).toBeDefined();
    expect(requestedPages[requestedPages.length - 1]).toBe(1);
  });

  it('recovers from list error via Retry, shows fallbacks when employee/branch directories fail, and handles status toggle error cleanly', async () => {
    const user = userEvent.setup();
    let failUsers = true;

    server.use(
      http.get('*/api/v1/users', () => {
        if (failUsers) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary user directory error',
                details: [],
                trace_id: 'trace-users-err',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json(
          makePagedUsers([
            INITIAL_USERS[0],
            { ...INITIAL_USERS[1], lockout_end: '2020-01-01T00:00:00.000Z' },
          ])
        );
      }),
      http.get('*/api/v1/employees', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Employee directory unavailable',
              details: [],
              trace_id: 'trace-emp-err',
            },
          },
          { status: 500 }
        )
      ),
      http.get('*/api/v1/branches', () =>
        HttpResponse.json(
          {
            error: {
              code: 'INTERNAL_SERVER_ERROR',
              message: 'Branch directory unavailable',
              details: [],
              trace_id: 'trace-branch-err',
            },
          },
          { status: 500 }
        )
      ),
      http.patch(
        '*/api/v1/users/:id',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'User status update failed',
                details: [],
                trace_id: 'trace-toggle-500',
              },
            },
            { status: 500 }
          ),
        { once: true }
      )
    );

    renderWithProviders(<UsersPage />);

    expect(
      await screen.findByText('Temporary user directory error')
    ).toBeDefined();

    failUsers = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('ph.mona@medcare.test')).toBeDefined();
    expect(await screen.findAllByText('Employee unavailable')).toHaveLength(2);
    expect(await screen.findByText('1 branch')).toBeDefined();

    // Past lockout_end does not render locked badge
    expect(screen.queryByText('Temporarily locked')).toBeNull();

    // Deactivate error renders cleanly inside confirmation modal with supportRef
    const monaRow = screen.getByText('ph.mona@medcare.test').closest('tr');
    if (!monaRow) throw new Error('Expected ph.mona@medcare.test row');
    await user.click(
      within(monaRow).getByRole('button', { name: 'Deactivate' })
    );
    const confirmDialog = screen.getByRole('dialog');
    await user.click(
      within(confirmDialog).getByRole('button', {
        name: 'Deactivate user account',
      })
    );
    expect(
      await within(confirmDialog).findByText(/User status update failed/i)
    ).toBeDefined();
    expect(within(confirmDialog).getByText('trace-toggle-500')).toBeDefined();
  });

  it('debounces rapid Login Accounts search typing by 300ms instead of firing per keystroke', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const user = userEvent.setup({ delay: null });
    const userListSizes: Array<string | null> = [];

    server.events.on('request:start', ({ request }) => {
      const url = new URL(request.url);
      if (url.pathname.endsWith('/api/v1/users')) {
        userListSizes.push(url.searchParams.get('page_size'));
      }
    });

    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    const initialCalls = userListSizes.length;

    const searchInput = screen.getByLabelText('Search users');
    await user.type(searchInput, 'mona');

    // Before 300ms debounce settles, no extra page_size=200 request fires
    await vi.advanceTimersByTimeAsync(200);
    expect(userListSizes.length).toBe(initialCalls);

    // After 300ms debounce settles, fires once with page_size=200 and filters list
    await vi.advanceTimersByTimeAsync(150);
    await waitFor(() => {
      expect(screen.queryByText('admin@medcare.test')).toBeNull();
      expect(userListSizes.length).toBe(initialCalls + 1);
    });
    expect(screen.getByText('ph.mona@medcare.test')).toBeDefined();
    expect(userListSizes[userListSizes.length - 1]).toBe('200');
    vi.useRealTimers();
  });

  it('creates a user account: excludes employees with active or inactive accounts, enforces 12-char password & branch_ids, and maps 409/422 errors', async () => {
    const user = userEvent.setup();

    // Make EMP-004 (Salma Nabil) active in employee directory while her user account (cashier.salma@medcare.test) is inactive:
    // proves useAllUsersQuery({ include_inactive: true }) still excludes EMP-004!
    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.json({
          items: INITIAL_EMPLOYEES.map((emp) =>
            emp.employee_no === 'EMP-004' ? { ...emp, is_active: true } : emp
          ),
          page: 1,
          page_size: 200,
          total_count: INITIAL_EMPLOYEES.length,
          next_cursor: null,
        })
      )
    );

    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    await screen.findByText('Omar Khaled');

    await user.click(screen.getByRole('button', { name: 'Add user' }));
    const dialog = screen.getByRole('dialog');

    const employeeSelect = within(dialog).getByLabelText('Employee');
    await waitFor(() => {
      expect(employeeSelect.hasAttribute('disabled')).toBe(false);
    });

    const optionTexts = Array.from(
      employeeSelect.querySelectorAll('option')
    ).map((option) => option.textContent ?? '');
    expect(optionTexts).toContain('EMP-003 — Karim Hassan');
    expect(optionTexts.some((text) => text.includes('EMP-001'))).toBe(false);
    expect(optionTexts.some((text) => text.includes('EMP-002'))).toBe(false);
    expect(optionTexts.some((text) => text.includes('EMP-004'))).toBe(false);

    // Role/scope transition: Admin -> ALL -> Pharmacist forces ASSIGNED
    const roleSelect = within(dialog).getByLabelText('Role');
    const scopeSelect = within(dialog).getByLabelText('Branch scope');
    if (!(scopeSelect instanceof HTMLSelectElement)) {
      throw new Error('Expected Branch scope select');
    }

    await user.selectOptions(roleSelect, 'Admin');
    await user.selectOptions(scopeSelect, 'ALL');
    expect(scopeSelect.value).toBe('ALL');
    expect(within(dialog).queryByText('Permitted branches')).toBeNull();

    await user.selectOptions(roleSelect, 'Pharmacist');
    expect(scopeSelect.value).toBe('ASSIGNED');
    expect(within(dialog).getByText('Permitted branches')).toBeDefined();

    // 11-character password fails Stage 1 12-char minimum validation
    const passwordInput = within(dialog).getByLabelText('Password');
    expect(passwordInput.getAttribute('placeholder')).toBe(
      'Minimum 12 characters'
    );
    await user.type(passwordInput, '11charsPass');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create user' })
    );

    expect(
      await within(dialog).findByText('Employee is required')
    ).toBeDefined();
    expect(within(dialog).getByText('Username is required')).toBeDefined();
    expect(
      within(dialog).getByText('Password must be at least 12 characters')
    ).toBeDefined();
    expect(
      within(dialog).getByText(
        'Select at least one branch for Selected branches access'
      )
    ).toBeDefined();

    // BranchAccessSelector renders active MED-DT & MED-ALX with branch_code and excludes inactive MED-GZ
    const dtChip = await within(dialog).findByRole('button', {
      name: /MED-DT/i,
    });
    expect(
      within(dialog).getByRole('button', { name: /MED-ALX/i })
    ).toBeDefined();
    expect(
      within(dialog).queryByRole('button', { name: /MED-GZ/i })
    ).toBeNull();

    // Duplicate username -> 409 CONFLICT
    await user.selectOptions(employeeSelect, KARIM_EMPLOYEE_ID);
    await user.type(
      within(dialog).getByLabelText('Username'),
      'admin@medcare.test'
    );
    await user.clear(passwordInput);
    await user.type(passwordInput, 'StrongPass12!');
    await user.click(dtChip);
    expect(dtChip.getAttribute('aria-pressed')).toBe('true');

    await user.click(
      within(dialog).getByRole('button', { name: 'Create user' })
    );
    expect(
      await within(dialog).findByText(
        /Username "admin@medcare\.test" is already taken/i
      )
    ).toBeDefined();
    expect(
      within(dialog).getByText(
        'Username must be unique within the organization.'
      )
    ).toBeDefined();

    // 422 field error maps onto field without duplicate banner/toast
    server.use(
      http.post(
        '*/api/v1/users',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Server rejected user creation',
                trace_id: 'trace-create-422',
                details: [
                  {
                    field: 'username',
                    issue: 'Username contains reserved word',
                  },
                ],
              },
            },
            { status: 422 }
          ),
        { once: true }
      )
    );

    const usernameInput = within(dialog).getByLabelText('Username');
    await user.clear(usernameInput);
    await user.type(usernameInput, 'ph.karim@medcare.test');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create user' })
    );

    expect(
      await within(dialog).findByText('Username contains reserved word')
    ).toBeDefined();
    expect(screen.queryByText(/Server rejected user creation/i)).toBeNull();

    // Retry succeeds with 201 Created and branch_ids: [MED_DT_ID]
    await user.click(
      within(dialog).getByRole('button', { name: 'Create user' })
    );
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(await screen.findByText('ph.karim@medcare.test')).toBeDefined();

    // All active employees now have user accounts -> Create modal disables submit with No eligible employees alert
    await user.click(screen.getByRole('button', { name: 'Add user' }));
    const nextDialog = screen.getByRole('dialog');
    expect(
      await within(nextDialog).findByText('No eligible employees')
    ).toBeDefined();
    expect(
      within(nextDialog)
        .getByRole('button', { name: 'Create user' })
        .hasAttribute('disabled')
    ).toBe(true);
  });

  it('blocks employee selection while multi-page user accounts load, retries directory errors, and excludes page 2 accounts once loaded', async () => {
    const user = userEvent.setup();
    let releaseSecondPage: (() => void) | undefined;
    let secondPageGate = new Promise<void>((resolve) => {
      releaseSecondPage = resolve;
    });
    let failSecondPage = true;
    let failBranches = true;

    server.use(
      http.get('*/api/v1/users', async ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? '1');
        if (page === 2) {
          await secondPageGate;
          if (failSecondPage) {
            return HttpResponse.json(
              {
                error: {
                  code: 'INTERNAL_SERVER_ERROR',
                  message: 'Second users page failed',
                  details: [],
                  trace_id: 'trace-users-p2',
                },
              },
              { status: 500 }
            );
          }
          return HttpResponse.json(
            makePagedUsers([INITIAL_USERS[1], INITIAL_USERS[2]], {
              page: 2,
              page_size: 1,
              total_count: 3,
              next_cursor: null,
            })
          );
        }

        return HttpResponse.json(
          makePagedUsers([INITIAL_USERS[0]], {
            page: 1,
            page_size: 1,
            total_count: 3,
            next_cursor: '2',
          })
        );
      }),
      http.get('*/api/v1/branches', () => {
        if (failBranches) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Branches failed',
                details: [],
                trace_id: 'trace-branches-500',
              },
            },
            { status: 500 }
          );
        }
        return undefined;
      })
    );

    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    await screen.findByText('Omar Khaled');

    await user.click(screen.getByRole('button', { name: 'Add user' }));
    const dialog = screen.getByRole('dialog');
    const employeeSelect = within(dialog).getByLabelText('Employee');
    const submitButton = within(dialog).getByRole('button', {
      name: 'Create user',
    });

    // 1. While page 2 of users is in flight, Employee select & Submit are disabled
    expect(employeeSelect.hasAttribute('disabled')).toBe(true);
    expect(submitButton.hasAttribute('disabled')).toBe(true);
    expect(
      Array.from(employeeSelect.querySelectorAll('option')).map(
        (opt) => opt.textContent ?? ''
      )
    ).toEqual(['Loading employees...']);

    // 2. Page 2 fails + branches failed -> shows both directory warning alerts with Retry buttons
    releaseSecondPage?.();
    expect(
      await within(dialog).findByText('Employees unavailable')
    ).toBeDefined();
    expect(within(dialog).getByText('Branches unavailable')).toBeDefined();
    expect(employeeSelect.hasAttribute('disabled')).toBe(true);
    expect(submitButton.hasAttribute('disabled')).toBe(true);

    // 3. Retry both directories -> resolves page 2 and excludes EMP-001, EMP-002, EMP-004
    failSecondPage = false;
    failBranches = false;
    secondPageGate = new Promise<void>((resolve) => {
      releaseSecondPage = resolve;
    });

    const retryButtons = within(dialog).getAllByRole('button', {
      name: 'Retry',
    });
    await user.click(retryButtons[0]);
    await user.click(retryButtons[1]);
    expect(employeeSelect.hasAttribute('disabled')).toBe(true);

    releaseSecondPage?.();
    await waitFor(() => {
      expect(within(dialog).queryByText('Employees unavailable')).toBeNull();
      expect(within(dialog).queryByText('Branches unavailable')).toBeNull();
      expect(employeeSelect.hasAttribute('disabled')).toBe(false);
    });

    const readyOptionTexts = Array.from(
      employeeSelect.querySelectorAll('option')
    ).map((opt) => opt.textContent ?? '');
    expect(readyOptionTexts).toContain('EMP-003 — Karim Hassan');
    expect(readyOptionTexts.some((text) => text.includes('EMP-001'))).toBe(
      false
    );
    expect(readyOptionTexts.some((text) => text.includes('EMP-002'))).toBe(
      false
    );
    expect(
      await within(dialog).findByRole('button', { name: /MED-DT/i })
    ).toBeDefined();
  });

  it('prevents an ASSIGNED edit when the employee home branch is inactive', async () => {
    const user = userEvent.setup();
    const employees = INITIAL_EMPLOYEES.map((e) =>
      e.full_name === 'Mona Adel'
        ? { ...e, branch_id: MOCK_BRANCH_IDS.GIZA }
        : e
    );
    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.json({
          items: employees,
          page: 1,
          page_size: 100,
          total_count: employees.length,
          next_cursor: null,
        })
      )
    );
    renderWithProviders(<UsersPage />);
    const row = await screen.findByRole('row', { name: /Mona Adel/i });
    await user.click(within(row).getByRole('button', { name: 'Edit' }));
    const dlg = within(screen.getByRole('dialog'));
    expect(
      await dlg.findByRole('button', { name: /Giza Storage/i })
    ).toHaveProperty('disabled', true);
    await user.click(dlg.getByRole('switch', { name: 'Active account' }));
    expect(dlg.getByRole('button', { name: 'Save changes' })).toHaveProperty(
      'disabled',
      true
    );
    expect(dlg.getByText(/home branch must be active/i)).toBeTruthy();
  });

  it('pre-populates branch_ids on ph.mona@medcare.test, tracks effective changes, sends branch_ids in PATCH, maps 422 errors, and stabilizes Idempotency-Key on retry', async () => {
    const user = userEvent.setup();
    const seenKeys: Array<string | null> = [];
    const seenBodies: Array<Record<string, unknown>> = [];
    let attempt = 0;

    server.use(
      http.patch('*/api/v1/users/:id', async ({ request }) => {
        attempt += 1;
        seenKeys.push(request.headers.get('Idempotency-Key'));
        const body: unknown = await request.json().catch(() => null);
        if (isRecord(body)) {
          seenBodies.push(body);
        }
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Edit rejected by server',
                trace_id: 'trace-edit-422',
                details: [
                  {
                    field: 'branch_ids[1]',
                    issue: 'Branch cannot be assigned',
                  },
                ],
              },
            },
            { status: 422 }
          );
        }
        if (attempt === 2) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Temporary user save failure',
                details: [],
                trace_id: 'trace-patch-retry',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json({
          ...INITIAL_USERS[1],
          role: 'Cashier',
          branch_ids: [MED_ALX_ID, MED_DT_ID],
        });
      })
    );

    renderWithProviders(<UsersPage />);
    await screen.findByText('ph.mona@medcare.test');
    await screen.findByText('Mona Adel');

    const monaRow = screen.getByText('ph.mona@medcare.test').closest('tr');
    if (!monaRow) {
      throw new Error('Expected ph.mona@medcare.test row');
    }
    await user.click(within(monaRow).getByRole('button', { name: 'Edit' }));

    const dialog = screen.getByRole('dialog');
    const usernameInput = within(dialog).getByLabelText('Username');
    expect(usernameInput.hasAttribute('disabled')).toBe(true);
    expect(usernameInput.hasAttribute('readonly')).toBe(true);
    expect(within(dialog).queryByLabelText(/password/i)).toBeNull();
    expect(
      within(dialog).queryByText(/Current branch grants are unavailable/i)
    ).toBeNull();

    // Legacy grant contains Downtown but Mona's employee home is Alexandria.
    const dtChip = await within(dialog).findByRole('button', {
      name: /MED-DT/i,
    });
    const alxChip = within(dialog).getByRole('button', { name: /MED-ALX/i });
    const saveButton = within(dialog).getByRole('button', {
      name: 'Save changes',
    });
    expect(dtChip.getAttribute('aria-pressed')).toBe('true');
    expect(alxChip.getAttribute('aria-pressed')).toBe('true');
    expect(alxChip).toHaveProperty('disabled', true);
    expect(within(alxChip).getByText('Home Branch (Required)')).toBeDefined();
    await user.click(alxChip);
    await user.click(dtChip);
    expect(dtChip.getAttribute('aria-pressed')).toBe('false');
    expect(alxChip.getAttribute('aria-pressed')).toBe('true');
    expect(saveButton).toHaveProperty('disabled', false);
    expect(seenBodies).toHaveLength(0);
    await user.click(dtChip);
    await user.selectOptions(within(dialog).getByLabelText('Role'), 'Cashier');

    // Attempt 1 -> 422 branch_ids[1] maps onto branch_ids field without duplicate toast
    await user.click(saveButton);
    expect(
      await within(dialog).findByText('Branch cannot be assigned')
    ).toBeDefined();
    expect(screen.queryByText(/Edit rejected by server/i)).toBeNull();

    // Attempt 2 -> 500 error banner; Attempt 3 -> 200 OK with identical Idempotency-Key
    await user.click(saveButton);
    expect(
      await within(dialog).findByText(/Temporary user save failure/i)
    ).toBeDefined();

    await user.click(saveButton);
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    expect(seenKeys).toHaveLength(3);
    expect(seenKeys[0]).not.toBeNull();
    expect(seenKeys[0]).toBe(seenKeys[1]);
    expect(seenKeys[1]).toBe(seenKeys[2]);
    expect(seenBodies[0]).toEqual({
      role: 'Cashier',
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_ALX_ID, MED_DT_ID],
      is_active: true,
    });
    expect('branch_access' in (seenBodies[0] ?? {})).toBe(false);
  });

  it('enforces self-edit hierarchical protection on admin@medcare.test and allows editing ALL <-> ASSIGNED when signed in as another Admin', async () => {
    const user = userEvent.setup();

    renderWithProviders(<UsersPage />);
    await screen.findByText('admin@medcare.test');

    const adminRow = screen.getByText('admin@medcare.test').closest('tr');
    if (!adminRow) {
      throw new Error('Expected admin@medcare.test row');
    }

    // 1. Signed in as admin@medcare.test (self + ALL): Edit, Reset password, and Revoke sessions are disabled
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Edit' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Reset password' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Revoke sessions' })
        .hasAttribute('disabled')
    ).toBe(true);

    // 2. Signed in as a different Admin: editing admin@medcare.test allows ALL <-> ASSIGNED and protects active Org Admin deactivation
    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      user_id: OTHER_ADMIN_USER_ID,
      username: 'root.admin@medcare.test',
    });

    const seenBodies: Array<Record<string, unknown>> = [];

    await user.click(within(adminRow).getByRole('button', { name: 'Edit' }));
    const dialog = screen.getByRole('dialog');
    expect(
      within(dialog).queryByText(
        'You cannot change your own role, branch scope, or active status.'
      )
    ).toBeNull();

    const saveButton = within(dialog).getByRole('button', {
      name: 'Save changes',
    });

    // Switching ALL -> ASSIGNED -> locked MED-DT -> switching back to ALL clears effective changes
    await user.selectOptions(
      within(dialog).getByLabelText('Branch scope'),
      'ASSIGNED'
    );
    const home = await within(dialog).findByRole('button', { name: /MED-DT/i });
    expect(home).toHaveProperty('disabled', true);
    expect(home.getAttribute('aria-pressed')).toBe('true');
    await user.click(home);
    expect(home.getAttribute('aria-pressed')).toBe('true');
    await user.selectOptions(
      within(dialog).getByLabelText('Branch scope'),
      'ALL'
    );
    expect(saveButton.hasAttribute('disabled')).toBe(true);

    // Switching to ALL clears extra branch selections (prevents privilege creep)
    const scope = within(dialog).getByLabelText('Branch scope');
    await user.selectOptions(scope, 'ASSIGNED');
    const extra = () =>
      within(dialog).getByRole('button', { name: /MED-ALX/i });
    await user.click(extra());
    await user.selectOptions(scope, 'ALL');
    await user.selectOptions(scope, 'ASSIGNED');
    expect(extra().getAttribute('aria-pressed')).toBe('false');
    await user.selectOptions(scope, 'ALL');
    // Active organization-wide Admin accounts cannot be deactivated.
    const activeSwitch = within(dialog).getByRole('switch', {
      name: 'Active account',
    });
    expect(activeSwitch.hasAttribute('disabled')).toBe(true);
    expect(within(dialog).getByText('Protected account')).toBeDefined();

    // Switch Admin (ALL) -> Pharmacist (ASSIGNED) with MED-ALX and save
    server.use(
      http.patch('*/api/v1/users/:id', async ({ request }) => {
        const body: unknown = await request.json().catch(() => null);
        if (isRecord(body)) {
          seenBodies.push(body);
        }
        return HttpResponse.json({
          ...INITIAL_USERS[0],
          role: 'Pharmacist',
          branch_scope: 'ASSIGNED',
          branch_ids: [MED_DT_ID, MED_ALX_ID],
        });
      })
    );

    await user.selectOptions(
      within(dialog).getByLabelText('Role'),
      'Pharmacist'
    );
    await user.click(
      await within(dialog).findByRole('button', { name: /MED-ALX/i })
    );
    await user.click(saveButton);
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(seenBodies[0]).toEqual({
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_DT_ID, MED_ALX_ID],
      is_active: true,
    });
  });

  it('validates 12-char minimum & password match, resets state on Cancel, locks while pending, and clears locked badge on ph.mona@medcare.test after password reset', async () => {
    const user = userEvent.setup();
    renderWithProviders(<UsersPage />);
    await screen.findByText('ph.mona@medcare.test');

    const getMonaRow = () => {
      const row = screen.getByText('ph.mona@medcare.test').closest('tr');
      if (!row) {
        throw new Error('Expected ph.mona@medcare.test row');
      }
      return row;
    };

    expect(within(getMonaRow()).getByText('Temporarily locked')).toBeDefined();

    // 1. Open ResetPasswordModal, verify 12-char copy & validation, then Cancel -> resets state
    await user.click(
      within(getMonaRow()).getByRole('button', { name: 'Reset password' })
    );
    const firstDialog = screen.getByRole('dialog');
    expect(
      within(firstDialog).getByText(/at least 12 characters/i)
    ).toBeDefined();
    const firstNewPass = within(firstDialog).getByLabelText('New password');
    expect(firstNewPass.getAttribute('placeholder')).toBe(
      'Minimum 12 characters'
    );

    await user.type(firstNewPass, '11charsPass');
    await user.type(
      within(firstDialog).getByLabelText('Confirm password'),
      '11charsPass'
    );
    await user.click(
      within(firstDialog).getByRole('button', { name: 'Reset password' })
    );
    expect(
      await within(firstDialog).findByText(
        'Password must be at least 12 characters'
      )
    ).toBeDefined();

    await user.click(
      within(firstDialog).getByRole('button', { name: 'Cancel' })
    );
    expect(screen.queryByRole('dialog')).toBeNull();

    // 2. Reopen -> cleared; test mismatch + 422 field error + pending lock + unlock on success
    server.use(
      http.post(
        '*/api/v1/users/:id/password-reset',
        () =>
          HttpResponse.json(
            {
              error: {
                code: 'VALIDATION_ERROR',
                message: 'Password policy failure',
                details: [
                  {
                    field: 'new_password',
                    issue: 'Password cannot match recent history',
                  },
                ],
                trace_id: 'trace-reset-422',
              },
            },
            { status: 422 }
          ),
        { once: true }
      )
    );

    await user.click(
      within(getMonaRow()).getByRole('button', { name: 'Reset password' })
    );
    const secondDialog = screen.getByRole('dialog');
    expect(
      within(secondDialog).queryByText(
        'Password must be at least 12 characters'
      )
    ).toBeNull();

    const newPassInput = within(secondDialog).getByLabelText('New password');
    const confirmInput =
      within(secondDialog).getByLabelText('Confirm password');
    await user.type(newPassInput, 'ValidPass123!');
    await user.type(confirmInput, 'DifferentPass123!');
    await user.click(
      within(secondDialog).getByRole('button', { name: 'Reset password' })
    );
    expect(
      await within(secondDialog).findByText('Passwords do not match')
    ).toBeDefined();

    await user.clear(confirmInput);
    await user.type(confirmInput, 'ValidPass123!');
    await user.click(
      within(secondDialog).getByRole('button', { name: 'Reset password' })
    );
    expect(
      await within(secondDialog).findByText(
        'Password cannot match recent history'
      )
    ).toBeDefined();
    expect(screen.queryByText(/Password policy failure/i)).toBeNull();

    // Successful password reset clears lockout_end on ph.mona@medcare.test in MSW and refetches list
    await user.click(
      within(secondDialog).getByRole('button', { name: 'Reset password' })
    );
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(
      await screen.findByText('Password reset for ph.mona@medcare.test')
    ).toBeDefined();
    await waitFor(() => {
      expect(within(getMonaRow()).queryByText('Temporarily locked')).toBeNull();
    });
  });

  it('revokes active sessions with pending guard & stable Idempotency-Key on retry, and guards double submit from empty state', async () => {
    const user = userEvent.setup();
    const seenKeys: Array<string | null> = [];
    let attempt = 0;
    let resolvePending: (() => void) | undefined;
    const pendingGate = new Promise<void>((resolve) => {
      resolvePending = resolve;
    });

    server.use(
      http.post('*/api/v1/users/:id/revoke-sessions', async ({ request }) => {
        attempt += 1;
        seenKeys.push(request.headers.get('Idempotency-Key'));
        if (attempt === 1) {
          await pendingGate;
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Session revocation service unavailable',
                details: [],
                trace_id: 'trace-revoke-500',
              },
            },
            { status: 500 }
          );
        }
        return new HttpResponse(null, { status: 204 });
      })
    );

    renderWithProviders(<UsersPage />);
    await screen.findByText('ph.mona@medcare.test');

    const monaRow = screen.getByText('ph.mona@medcare.test').closest('tr');
    if (!monaRow) {
      throw new Error('Expected ph.mona@medcare.test row');
    }
    await user.click(
      within(monaRow).getByRole('button', { name: 'Revoke sessions' })
    );

    const dialog = screen.getByRole('dialog');
    expect(
      within(dialog).getByText(
        /Immediately signs this person out on all devices/i
      )
    ).toBeDefined();

    const revokeButton = within(dialog).getByRole('button', {
      name: 'Revoke sessions',
    });
    const cancelButton = within(dialog).getByRole('button', { name: 'Cancel' });

    await user.click(revokeButton);
    await waitFor(() => {
      expect(revokeButton.hasAttribute('disabled')).toBe(true);
      expect(cancelButton.hasAttribute('disabled')).toBe(true);
    });

    resolvePending?.();
    expect(
      await within(dialog).findByText(/Session revocation service unavailable/i)
    ).toBeDefined();
    expect(
      screen.getByText('trace-revoke-500').parentElement?.textContent
    ).toBe('Support ref: trace-revoke-500');

    await user.click(revokeButton);
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    expect(seenKeys).toHaveLength(2);
    expect(seenKeys[0]).not.toBeNull();
    expect(seenKeys[0]).toBe(seenKeys[1]);
    expect(
      await screen.findByText(
        'Active sessions revoked for ph.mona@medcare.test'
      )
    ).toBeDefined();

    // Empty state + double-submit lock on Create
    cleanup();
    server.use(
      http.get('*/api/v1/users', () =>
        HttpResponse.json(makePagedUsers([], { total_count: 0 }))
      )
    );

    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('No user accounts yet')).toBeDefined();

    const addButtons = screen.getAllByRole('button', { name: 'Add user' });
    await user.click(addButtons[addButtons.length - 1]);
    const createDialog = screen.getByRole('dialog');

    let postCalls = 0;
    let resolveCreate: (() => void) | undefined;
    const createGate = new Promise<void>((resolve) => {
      resolveCreate = resolve;
    });
    server.use(
      http.post('*/api/v1/users', async () => {
        postCalls += 1;
        await createGate;
        return HttpResponse.json(INITIAL_USERS[0], { status: 201 });
      })
    );

    const empSelect = within(createDialog).getByLabelText('Employee');
    await waitFor(() => {
      expect(empSelect.hasAttribute('disabled')).toBe(false);
    });
    await user.selectOptions(empSelect, KARIM_EMPLOYEE_ID);
    await user.type(
      within(createDialog).getByLabelText('Username'),
      'admin.karim@medcare.test'
    );
    await user.type(
      within(createDialog).getByLabelText('Password'),
      'StrongPass12!'
    );
    await user.selectOptions(
      within(createDialog).getByLabelText('Role'),
      'Admin'
    );
    await user.selectOptions(
      within(createDialog).getByLabelText('Branch scope'),
      'ALL'
    );

    const createSubmit = within(createDialog).getByRole('button', {
      name: 'Create user',
    });
    await user.click(createSubmit);
    await waitFor(() => {
      expect(createSubmit.hasAttribute('disabled')).toBe(true);
    });
    await user.click(createSubmit);
    expect(postCalls).toBe(1);

    resolveCreate?.();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
  });

  it('filters users by either assigned branch and never offers all branches', async () => {
    const user = userEvent.setup();
    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_DT_ID, MED_ALX_ID],
    });
    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('ph.mona@medcare.test')).toBeTruthy();
    const filter = screen.getByLabelText('Branch filter');
    expect(filter).toHaveProperty('length', 2);
    expect(filter).toHaveProperty('value', MED_DT_ID);
    await user.selectOptions(filter, MED_ALX_ID);
    await waitFor(() =>
      expect(screen.queryByText('ph.mona@medcare.test')).toBeNull()
    );
    expect(filter).toHaveProperty('value', MED_ALX_ID);
  });
  it('checks later account pages across both assigned branches before offering employees', async () => {
    const user = userEvent.setup();
    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_DT_ID, MED_ALX_ID],
    });
    const newEmployee = {
      ...INITIAL_EMPLOYEES[1],
      employee_id: '11111111-3333-4111-8111-000000000099',
      employee_no: 'EMP-099',
      full_name: 'New Alexandria Employee',
    };
    const seenBranches = new Set<string>();
    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.json({
          items: [...INITIAL_EMPLOYEES, newEmployee],
          page: 1,
          page_size: 200,
          total_count: 5,
          next_cursor: null,
        })
      ),
      http.get('*/api/v1/users', ({ request }) => {
        const params = new URL(request.url).searchParams;
        if (params.get('page_size') !== '200') return;
        const branch = params.get('branch_id') ?? '';
        seenBranches.add(branch);
        if (branch === MED_ALX_ID)
          return HttpResponse.json(makePagedUsers([], { page_size: 200 }));
        const page = Number(params.get('page'));
        const items =
          page === 1
            ? Array.from({ length: 200 }, (_, i) => ({
                ...INITIAL_USERS[0],
                user_id:
                  '11111111-4444-4111-8111-' +
                  String(i + 100).padStart(12, '0'),
              }))
            : [INITIAL_USERS[1]];
        return HttpResponse.json(
          makePagedUsers(items, { page, page_size: 200, total_count: 201 })
        );
      })
    );
    renderWithProviders(<UsersPage />);
    await user.click(await screen.findByRole('button', { name: 'Add user' }));
    const dialog = within(screen.getByRole('dialog'));
    expect(
      await dialog.findByRole('option', { name: /New Alexandria Employee/ })
    ).toBeDefined();
    expect(dialog.queryByRole('option', { name: /Mona Adel/ })).toBeNull();
    expect(seenBranches).toEqual(new Set([MED_DT_ID, MED_ALX_ID]));
  });

  it('enforces mandatory branch_id filter and hierarchical restrictions for ASSIGNED Admin on Cloud', async () => {
    const user = userEvent.setup();
    const seenUserQueries: URL[] = [];

    server.events.on('request:start', ({ request }) => {
      const url = new URL(request.url);
      if (request.method === 'GET' && url.pathname.endsWith('/api/v1/users')) {
        seenUserQueries.push(url);
      }
    });

    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      user_id: OTHER_ADMIN_USER_ID,
      username: 'branch.admin@medcare.test',
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_DT_ID],
    });

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('ph.mona@medcare.test')).toBeDefined();
    expect(screen.getByText('admin@medcare.test')).toBeDefined();
    expect(screen.getByText('Assigned branch administration')).toBeDefined();

    // Every GET /users request includes non-empty branch_id=MED_DT_ID
    expect(seenUserQueries.length).toBeGreaterThan(0);
    expect(
      seenUserQueries.every(
        (u) => u.searchParams.get('branch_id') === MED_DT_ID
      )
    ).toBe(true);

    // Branch filter hides "All branches" and lists only assigned branches
    const branchSelect = screen.getByLabelText('Branch filter');
    if (!(branchSelect instanceof HTMLSelectElement)) {
      throw new Error('Expected Branch filter select element');
    }
    expect(branchSelect.value).toBe(MED_DT_ID);
    const branchOptionValues = Array.from(branchSelect.options).map(
      (opt) => opt.value
    );
    expect(branchOptionValues).toEqual([MED_DT_ID]);
    expect(
      Array.from(branchSelect.options).some(
        (opt) => opt.textContent === 'All branches'
      )
    ).toBe(false);

    // Admin/ALL row is locked; assigned Pharmacist row is manageable
    const adminRow = screen.getByText('admin@medcare.test').closest('tr');
    const monaRow = screen.getByText('ph.mona@medcare.test').closest('tr');
    if (!adminRow || !monaRow) {
      throw new Error('Expected admin and mona rows');
    }

    expect(
      within(adminRow)
        .getByRole('button', { name: 'Deactivate' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Edit' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Reset password' })
        .hasAttribute('disabled')
    ).toBe(true);
    expect(
      within(adminRow)
        .getByRole('button', { name: 'Revoke sessions' })
        .hasAttribute('disabled')
    ).toBe(true);

    expect(
      within(monaRow)
        .getByRole('button', { name: 'Deactivate' })
        .hasAttribute('disabled')
    ).toBe(false);
    expect(
      within(monaRow)
        .getByRole('button', { name: 'Edit' })
        .hasAttribute('disabled')
    ).toBe(false);

    // Create modal restricts Role to Pharmacist/Cashier, locks Branch scope to ASSIGNED, and lists only MED-DT
    await user.click(screen.getByRole('button', { name: 'Add user' }));
    const createDialog = screen.getByRole('dialog');

    const roleSelect = within(createDialog).getByLabelText('Role');
    const scopeSelect = within(createDialog).getByLabelText('Branch scope');
    if (
      !(roleSelect instanceof HTMLSelectElement) ||
      !(scopeSelect instanceof HTMLSelectElement)
    ) {
      throw new Error('Expected Role and Branch scope selects');
    }

    expect(Array.from(roleSelect.options).map((opt) => opt.value)).toEqual([
      'Pharmacist',
      'Cashier',
    ]);
    expect(Array.from(scopeSelect.options).map((opt) => opt.value)).toEqual([
      'ASSIGNED',
    ]);
    expect(scopeSelect.disabled).toBe(true);

    expect(
      await within(createDialog).findByRole('button', { name: /MED-DT/i })
    ).toBeDefined();
    expect(
      within(createDialog).queryByRole('button', { name: /MED-ALX/i })
    ).toBeNull();

    // All GET /users calls (including useAllUsersQuery for Create modal) kept branch_id=MED_DT_ID
    await waitFor(() => {
      expect(
        within(createDialog).getByLabelText('Employee').hasAttribute('disabled')
      ).toBe(false);
    });
    expect(
      seenUserQueries.every(
        (u) => u.searchParams.get('branch_id') === MED_DT_ID
      )
    ).toBe(true);
  });

  it('renders read-only mode on BranchLocal with info notice and no write controls', async () => {
    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_DT_ID],
      runtime_mode: 'BranchLocal',
    });

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('ph.mona@medcare.test')).toBeDefined();
    expect(
      screen.getByText('User account changes require Central Office.')
    ).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Add user' })).toBeNull();
    expect(screen.queryByRole('switch')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Reset password' })).toBeNull();
    expect(
      screen.queryByRole('button', { name: 'Revoke sessions' })
    ).toBeNull();
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
  });

  it('auto-selects and locks the employee home branch on ASSIGNED scope, allows toggling extra branches, updates on employee switch, and submits locked + extra branches', async () => {
    const user = userEvent.setup();
    const LAYLA_EMPLOYEE_ID = '11111111-3333-4111-8111-000000000005';
    const capturedPayloads: Array<Record<string, unknown>> = [];

    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.json({
          items: [
            ...INITIAL_EMPLOYEES,
            {
              ...INITIAL_EMPLOYEES[2],
              employee_id: LAYLA_EMPLOYEE_ID,
              branch_id: MED_ALX_ID,
              employee_no: 'EMP-005',
              full_name: 'Layla Mansour',
              email: 'layla.mansour@medcare.test',
              is_active: true,
            },
          ],
          page: 1,
          page_size: 200,
          total_count: INITIAL_EMPLOYEES.length + 1,
          next_cursor: null,
        })
      ),
      http.post('*/api/v1/users', async ({ request }) => {
        const body: unknown = await request.json().catch(() => null);
        if (isRecord(body)) {
          capturedPayloads.push(body);
        }
        return HttpResponse.json(
          {
            user_id: '11111111-4444-4111-8111-000000000055',
            employee_id: LAYLA_EMPLOYEE_ID,
            organization_id: ORGANIZATION_ID,
            username: 'ph.layla@medcare.test',
            role: 'Pharmacist',
            branch_scope: 'ASSIGNED',
            branch_ids: [MED_ALX_ID, MED_DT_ID],
            is_active: true,
            access_failed_count: 0,
            lockout_end: null,
            last_login_at: null,
          },
          { status: 201 }
        );
      })
    );

    renderWithProviders(<UsersPage />);
    await screen.findByText('admin@medcare.test');

    await user.click(screen.getByRole('button', { name: 'Add user' }));
    const dialog = screen.getByRole('dialog');
    const employeeSelect = within(dialog).getByLabelText('Employee');
    await waitFor(() => {
      expect(employeeSelect.hasAttribute('disabled')).toBe(false);
    });

    // 1. Select Karim (home branch MED-DT): MED-DT auto-selected, disabled, and labeled "Home Branch (Required)"
    await user.selectOptions(employeeSelect, KARIM_EMPLOYEE_ID);
    const dtChip = await within(dialog).findByRole('button', {
      name: /MED-DT/i,
    });
    const alxChip = within(dialog).getByRole('button', { name: /MED-ALX/i });

    await waitFor(() => {
      expect(dtChip.getAttribute('aria-pressed')).toBe('true');
      expect(dtChip.hasAttribute('disabled')).toBe(true);
    });
    expect(within(dtChip).getByText('Home Branch (Required)')).toBeDefined();
    expect(within(alxChip).queryByText('Home Branch (Required)')).toBeNull();
    expect(alxChip.hasAttribute('disabled')).toBe(false);
    expect(alxChip.getAttribute('aria-pressed')).toBe('false');

    // Clicking locked home branch cannot uncheck it; extra branch can be checked and unchecked freely
    await user.click(dtChip);
    expect(dtChip.getAttribute('aria-pressed')).toBe('true');
    await user.click(alxChip);
    expect(alxChip.getAttribute('aria-pressed')).toBe('true');
    await user.click(alxChip);
    expect(alxChip.getAttribute('aria-pressed')).toBe('false');

    // 2. Switch to Layla (home branch MED-ALX): MED-ALX becomes auto-selected & locked, MED-DT unlocks
    await user.selectOptions(employeeSelect, LAYLA_EMPLOYEE_ID);
    await waitFor(() => {
      expect(alxChip.getAttribute('aria-pressed')).toBe('true');
      expect(alxChip.hasAttribute('disabled')).toBe(true);
      expect(dtChip.hasAttribute('disabled')).toBe(false);
    });
    expect(within(alxChip).getByText('Home Branch (Required)')).toBeDefined();
    expect(within(dtChip).queryByText('Home Branch (Required)')).toBeNull();
    expect(dtChip.getAttribute('aria-pressed')).toBe('false');

    // 3. Add MED-DT as extra branch and submit -> POST payload contains locked home branch + extra branch
    await user.click(dtChip);
    expect(dtChip.getAttribute('aria-pressed')).toBe('true');
    await user.type(
      within(dialog).getByLabelText('Username'),
      'ph.layla@medcare.test'
    );
    await user.type(within(dialog).getByLabelText('Password'), 'StrongPass12!');
    await user.click(
      within(dialog).getByRole('button', { name: 'Create user' })
    );

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(capturedPayloads).toHaveLength(1);
    expect(capturedPayloads[0]).toMatchObject({
      employee_id: LAYLA_EMPLOYEE_ID,
      branch_scope: 'ASSIGNED',
      branch_ids: [MED_ALX_ID, MED_DT_ID],
    });
  });

  it('renders No assigned branches empty state instead of infinite skeleton when ASSIGNED Admin has zero branches', async () => {
    setSignedInUser({
      ...SELF_ADMIN_CONTEXT,
      branch_scope: 'ASSIGNED',
      branch_ids: [],
    });

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('No assigned branches')).toBeDefined();
    expect(
      screen.queryByRole('status', { name: 'Loading user accounts' })
    ).toBeNull();
  });

  it('requests only page 1 of employees on cold mount even when total_count exceeds page_size (PERF-005)', async () => {
    const requestedEmployeePages: string[] = [];
    server.use(
      http.get('*/api/v1/employees', ({ request }) => {
        const url = new URL(request.url);
        requestedEmployeePages.push(url.searchParams.get('page') ?? '');
        return HttpResponse.json({
          items: INITIAL_EMPLOYEES,
          page: 1,
          page_size: 200,
          total_count: 250,
          next_cursor: null,
        });
      })
    );

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('Omar Khaled')).toBeDefined();
    expect(requestedEmployeePages).toEqual(['1']);
  });

  it('shows Branch access restricted without Retry on 403 FORBIDDEN_BRANCH list error (IDN-07)', async () => {
    server.use(
      http.get('*/api/v1/users', () =>
        HttpResponse.json(
          {
            error: {
              code: 'FORBIDDEN_BRANCH',
              message:
                'You are not authorized to access or perform operations on this branch.',
              details: [],
              trace_id: 'trace-users-403-branch',
            },
          },
          { status: 403 }
        )
      )
    );

    renderWithProviders(<UsersPage />);

    expect(await screen.findByText('Branch access restricted')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });

  it('surfaces missingEmployeesQuery failure alert with supportRef and Retry on page-2 employee hydration failure (IDN-16)', async () => {
    const user = userEvent.setup();
    let failHydration = true;

    server.use(
      http.get('*/api/v1/employees', () =>
        HttpResponse.json({
          items: [INITIAL_EMPLOYEES[0]],
          page: 1,
          page_size: 200,
          total_count: 250,
          next_cursor: '2',
        })
      ),
      http.get('*/api/v1/employees/:id', () => {
        if (failHydration) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Employee detail fetch failed',
                details: [],
                trace_id: 'trace-hydrate-500',
              },
            },
            { status: 500 }
          );
        }
        return HttpResponse.json(INITIAL_EMPLOYEES[1]);
      })
    );

    renderWithProviders(<UsersPage />);

    expect(
      await screen.findByText('Some employee details could not be loaded')
    ).toBeDefined();
    expect(screen.getByText('trace-hydrate-500')).toBeDefined();

    failHydration = false;
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('Mona Adel')).toBeDefined();
  });

  it('surfaces Branch access restricted and Central Office required cleanly in RevokeSessionsModal (IDN-10, IDN-11, IDN-14)', async () => {
    const user = userEvent.setup();
    let attempt = 0;
    server.use(
      http.post('*/api/v1/users/:id/revoke-sessions', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'FORBIDDEN_BRANCH',
                message:
                  'You are not authorized to access or perform operations on this branch.',
                details: [],
                trace_id: 'trace-revoke-403-br',
              },
            },
            { status: 403 }
          );
        }
        return HttpResponse.json(
          {
            error: {
              code: 'NOT_FOUND',
              message:
                'Cloud-only endpoints are not available on the BranchLocal runtime.',
              details: [],
              trace_id: 'trace-revoke-404-rt',
            },
          },
          { status: 404 }
        );
      })
    );

    renderWithProviders(<UsersPage />);
    const monaRow = (await screen.findByText('ph.mona@medcare.test')).closest(
      'tr'
    );
    if (!monaRow) throw new Error('Expected ph.mona@medcare.test row');

    await user.click(
      within(monaRow).getByRole('button', { name: 'Revoke sessions' })
    );
    const dialog = screen.getByRole('dialog');

    await user.click(
      within(dialog).getByRole('button', { name: 'Revoke sessions' })
    );
    expect(
      await within(dialog).findByText('Branch access restricted')
    ).toBeDefined();

    await user.click(
      within(dialog).getByRole('button', { name: 'Revoke sessions' })
    );
    expect(
      await within(dialog).findByText('Central Office required')
    ).toBeDefined();
    expect(within(dialog).getByText(/Central Office \(Cloud\)/i)).toBeDefined();
  });

  it('paginates Inactive status filter cleanly with Pagination footer and exposes title tooltips on usernames (TA-03, TA-13)', async () => {
    const user = userEvent.setup();
    renderWithProviders(<UsersPage />);
    expect(await screen.findByText('admin@medcare.test')).toBeDefined();
    expect(screen.getByTitle('admin@medcare.test')).toBeDefined();

    await user.click(
      within(
        screen.getByRole('group', { name: 'Account status filter' })
      ).getByRole('button', { name: 'Inactive' })
    );
    expect(await screen.findByText('cashier.salma@medcare.test')).toBeDefined();
    expect(screen.getByText('Showing 1–1 of 1')).toBeDefined();
  });
});
