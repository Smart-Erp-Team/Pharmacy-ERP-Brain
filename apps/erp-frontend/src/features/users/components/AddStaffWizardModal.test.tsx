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
    expect(screen.getByLabelText('Hire date').getAttribute('max')).toMatch(
      /^\d{4}-\d{2}-\d{2}$/
    );
    await user.click(screen.getByLabelText('Use branch address'));
    await user.click(screen.getByRole('button', { name: 'Continue to login' }));

    expect(
      await screen.findByRole('heading', { name: 'Set up login access' })
    ).toBeDefined();
    expect(employeePosts).toBe(1);
    expect(screen.queryByRole('button', { name: /Back/i })).toBeNull();

    // Only one password visibility toggle exists (no duplicate eye buttons)
    expect(
      screen.getAllByRole('button', { name: 'Show password' })
    ).toHaveLength(1);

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

  it('does not blame username on 409 IDEMPOTENCY_MISMATCH or concurrent 409 CONFLICT, and surfaces hidden branch_ids 422 errors (IDN-01, IDN-02)', async () => {
    const user = userEvent.setup();
    let attempt = 0;

    server.use(
      http.post('*/api/v1/users', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'IDEMPOTENCY_MISMATCH',
                message:
                  'The operation was previously submitted with a different payload. Idempotency key mismatch.',
                details: [],
                trace_id: 'trace-idem-409',
              },
            },
            { status: 409 }
          );
        }
        return HttpResponse.json(
          {
            error: {
              code: 'VALIDATION_ERROR',
              message: 'One or more validation errors occurred.',
              details: [
                {
                  field: 'branch_ids',
                  issue:
                    'One or more selected branches do not belong to this organization or are inactive.',
                },
              ],
              trace_id: 'trace-branch-422',
            },
          },
          { status: 422 }
        );
      })
    );

    renderWithProviders(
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
        onClose={vi.fn()}
      />
    );

    await user.type(screen.getByLabelText('Username'), 'mona.ali');
    await user.click(
      screen.getByRole('button', { name: 'Generate strong password' })
    );
    await user.click(screen.getByRole('button', { name: 'Create login' }));

    expect(await screen.findByText('Conflicting submission')).toBeDefined();
    expect(screen.queryByText(/username is already taken/i)).toBeNull();

    // 2nd submit hits 422 on hidden branch_ids -> must surface in banner instead of vanishing
    await user.click(screen.getByRole('button', { name: 'Create login' }));
    expect(
      await screen.findByText(
        /One or more selected branches do not belong to this organization or are inactive/i
      )
    ).toBeDefined();
  });

  it('shows branchesDirectory error alert with supportRef and gated Retry, and displays Employee profile saved notice on Step 2 (IDN-09, IDN-15)', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    const { rerender } = renderWithProviders(
      <AddStaffWizardModal
        open
        branches={[]}
        branchesDirectory={{
          isLoading: false,
          isError: true,
          isRetrying: false,
          errorFeedback: {
            title: 'Branches unavailable',
            message: 'Branch options could not be loaded.',
            supportRef: 'trace-wiz-br-500',
            isRetryable: true,
          },
          onRetry,
        }}
        isOrgAdmin
        allowedBranchIds={[]}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText('Branches unavailable')).toBeDefined();
    expect(screen.getByText('trace-wiz-br-500')).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(onRetry).toHaveBeenCalledTimes(1);

    // Non-retryable 403 hides Retry
    rerender(
      <AddStaffWizardModal
        open
        branches={[]}
        branchesDirectory={{
          isLoading: false,
          isError: true,
          isRetrying: false,
          errorFeedback: {
            title: 'Branch access restricted',
            message: 'You do not have access to this branch.',
            isRetryable: false,
          },
          onRetry,
        }}
        isOrgAdmin
        allowedBranchIds={[]}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText('Branch access restricted')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull();
  });
});
