/** @vitest-environment jsdom */
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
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
import {
  INITIAL_BRANCHES,
  resetMockBranches,
} from '../../../mocks/branchHandlers';
import { resetMockEmployees } from '../../../mocks/employeeHandlers';
import { handlers, setMockCapabilities } from '../../../mocks/handlers';
import { resetMockUsers } from '../../../mocks/userHandlers';
import { renderWithProviders } from '../../../test/renderWithProviders';
import { AddStaffWizardModal } from './AddStaffWizardModal';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterAll(() => server.close());
afterEach(() => {
  cleanup();
  server.resetHandlers();
});

describe('AddStaffWizardModal', () => {
  beforeEach(() => {
    resetMockBranches();
    resetMockEmployees();
    resetMockUsers();
    setMockCapabilities({ stage: 2, runtime_mode: 'Cloud' });
  });

  it('completes Step 1 (with Use branch address) and Step 2 (crypto password generator)', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    let employeePosts = 0;
    let userPayload: Record<string, unknown> | null = null;

    server.use(
      http.post('*/api/v1/employees', async ({ request }) => {
        employeePosts += 1;
        const body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(
          {
            employee_id: '11111111-3333-4111-8111-999999999999',
            organization_id: 'org-1',
            branch_id: body.branch_id,
            employee_no: body.employee_no,
            full_name: body.full_name,
            job_title: body.job_title,
            email: body.email ?? null,
            phone: body.phone ?? null,
            hired_on: body.hired_on,
            is_active: true,
            address: body.address,
            created_at: '2026-01-01T00:00:00Z',
            updated_at: '2026-01-01T00:00:00Z',
          },
          { status: 201 }
        );
      }),
      http.post('*/api/v1/users', async ({ request }) => {
        userPayload = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(
          {
            user_id: '11111111-4444-4111-8111-999999999999',
            employee_id: userPayload.employee_id,
            organization_id: 'org-1',
            username: userPayload.username,
            role: userPayload.role,
            branch_scope: userPayload.branch_scope,
            branch_ids: userPayload.branch_ids,
            is_active: true,
            last_login_at: null,
            lockout_end: null,
            access_failed_count: 0,
          },
          { status: 201 }
        );
      })
    );

    renderWithProviders(
      <AddStaffWizardModal
        open
        branches={[INITIAL_BRANCHES[0]]}
        isOrgAdmin
        allowedBranchIds={[]}
        onClose={onClose}
      />
    );

    await user.type(screen.getByLabelText('Full name'), 'Sara Hassan');
    await user.click(screen.getByLabelText('Use branch address'));
    await user.click(screen.getByRole('button', { name: 'Continue to login' }));

    expect(
      await screen.findByRole('heading', { name: 'Set up login access' })
    ).toBeDefined();
    expect(employeePosts).toBe(1);
    expect(screen.queryByRole('button', { name: /Back/i })).toBeNull();

    // Non-Admin roles hide the branch scope selector
    expect(screen.queryByLabelText('Branch access')).toBeNull();

    await user.type(screen.getByLabelText('Username'), 'sara.hassan');
    await user.click(
      screen.getByRole('button', { name: 'Generate strong password' })
    );
    const passwordInput = screen.getByLabelText('Password') as HTMLInputElement;
    expect(passwordInput.value.length).toBeGreaterThanOrEqual(16);

    await user.click(screen.getByRole('button', { name: 'Create login' }));
    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1));
    expect(userPayload).toMatchObject({
      username: 'sara.hassan',
      role: 'Pharmacist',
      branch_scope: 'ASSIGNED',
      branch_ids: [INITIAL_BRANCHES[0].branch_id],
    });
  });

  it('hides Admin role option for ASSIGNED-scope Admins and disambiguates 409 conflict messages', async () => {
    const user = userEvent.setup();
    const onGoToLoginAccounts = vi.fn();
    const onClose = vi.fn();

    const { rerender } = renderWithProviders(
      <AddStaffWizardModal
        open
        branches={[INITIAL_BRANCHES[0]]}
        isOrgAdmin={false}
        allowedBranchIds={[INITIAL_BRANCHES[0].branch_id]}
        onClose={onClose}
      />
    );

    const roleSelect = screen.getByLabelText('Role');
    expect(
      Array.from(roleSelect.querySelectorAll('option')).map((o) => o.value)
    ).toEqual(['Pharmacist', 'Cashier']);

    server.use(
      http.post('*/api/v1/users', () =>
        HttpResponse.json(
          {
            error: {
              code: 'CONFLICT',
              message: 'This employee already has a user account.',
              details: [],
              trace_id: 'trace-1',
            },
          },
          { status: 409 }
        )
      )
    );

    rerender(
      <AddStaffWizardModal
        open
        branches={[INITIAL_BRANCHES[0]]}
        isOrgAdmin
        allowedBranchIds={[]}
        initialEmployee={{
          employee_id: '11111111-3333-4111-8111-000000000010',
          organization_id: 'org-1',
          branch_id: INITIAL_BRANCHES[0].branch_id,
          employee_no: 'EMP-010',
          full_name: 'Mona Ali',
          job_title: 'Pharmacist',
          email: null,
          phone: null,
          hired_on: '2026-01-01',
          is_active: true,
          address: INITIAL_BRANCHES[0].address,
          created_at: '2026-01-01T00:00:00Z',
          updated_at: '2026-01-01T00:00:00Z',
        }}
        onGoToLoginAccounts={onGoToLoginAccounts}
        onClose={onClose}
      />
    );

    await user.type(screen.getByLabelText('Username'), 'mona.ali');
    await user.click(
      screen.getByRole('button', { name: 'Generate strong password' })
    );
    await user.click(screen.getByRole('button', { name: 'Create login' }));

    expect(
      await screen.findByText('This employee already has a login account.')
    ).toBeDefined();
    await user.click(
      screen.getByRole('button', { name: 'Go to Login Accounts' })
    );
    expect(onGoToLoginAccounts).toHaveBeenCalledTimes(1);
  });
});
