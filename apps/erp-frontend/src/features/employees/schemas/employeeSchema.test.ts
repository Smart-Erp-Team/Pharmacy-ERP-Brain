import { describe, it, expect, vi } from 'vitest';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import type { Employee } from '../../../types/api';
import {
  applyEmployeeFormApiError,
  buildEmployeeFormErrorFeedback,
  formatEmployeeActionError,
} from './employeeErrorMapper';
import {
  createEmployeeFormSchema,
  DEFAULT_EMPLOYEE_FORM_VALUES,
  employeeDtoToFormValues,
  employeeFormSchema,
  getTodayIsoDate,
  toEmployeeCreatePayload,
  toUpdateEmployeePayload,
  type EmployeeFormValues,
} from './employeeSchema';

const VALID_BRANCH_ID = '11111111-2222-4111-8111-000000000001';
const SECOND_BRANCH_ID = '11111111-2222-4111-8111-000000000002';

const BASE_EMPLOYEE: Employee = {
  employee_id: '11111111-3333-4111-8111-000000000010',
  organization_id: '11111111-1111-4111-8111-111111111101',
  branch_id: VALID_BRANCH_ID,
  employee_no: 'EMP-010',
  full_name: 'Nadia Samir',
  email: null,
  phone: null,
  job_title: 'Clinical Pharmacist',
  hired_on: '2026-02-15',
  is_active: true,
  address: {
    line1: '22 Nile Corniche',
    line2: null,
    city: 'Cairo',
    region: null,
    postal_code: null,
    country_code: 'EG',
  },
  created_at: '2026-02-15T09:00:00.000Z',
  updated_at: '2026-02-15T09:00:00.000Z',
};

describe('employeeSchema', () => {
  it('validates a complete employee payload, omits is_active on create, and omits immutable fields on patch', () => {
    const parsed = employeeFormSchema.parse({
      branch_id: ` ${VALID_BRANCH_ID} `,
      employee_no: ' EMP-010 ',
      full_name: ' Nadia Samir ',
      job_title: ' Clinical Pharmacist ',
      email: '',
      phone: '   ',
      hired_on: '2026-02-15',
      is_active: false,
      address: {
        line1: ' 22 Nile Corniche ',
        line2: '',
        city: ' Cairo ',
        region: '   ',
        postal_code: '',
        country_code: ' eg ',
      },
    });

    const createPayload = toEmployeeCreatePayload(parsed);
    expect(createPayload).toEqual({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-010',
      full_name: 'Nadia Samir',
      job_title: 'Clinical Pharmacist',
      email: null,
      phone: null,
      hired_on: '2026-02-15',
      address: {
        line1: '22 Nile Corniche',
        line2: null,
        city: 'Cairo',
        region: null,
        postal_code: null,
        country_code: 'EG',
      },
    });
    expect('is_active' in createPayload).toBe(false);

    const patchPayload = toUpdateEmployeePayload(parsed, BASE_EMPLOYEE);
    expect(patchPayload).toEqual({
      full_name: 'Nadia Samir',
      job_title: 'Clinical Pharmacist',
      email: null,
      phone: null,
      is_active: false,
      address: {
        line1: '22 Nile Corniche',
        line2: null,
        city: 'Cairo',
        region: null,
        postal_code: null,
        country_code: 'EG',
      },
    });
    expect('branch_id' in patchPayload).toBe(false);
    expect('employee_no' in patchPayload).toBe(false);
    expect('hired_on' in patchPayload).toBe(false);

    const transferPayload = toUpdateEmployeePayload(
      { ...parsed, branch_id: ` ${SECOND_BRANCH_ID} ` },
      BASE_EMPLOYEE
    );
    expect(transferPayload.branch_id).toBe(SECOND_BRANCH_ID);
  });

  it('keeps trimmed non-empty optional email and phone on create and patch payloads', () => {
    const parsed = employeeFormSchema.parse({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-011',
      full_name: 'Heba Nabil',
      job_title: ' Shift Lead ',
      email: ' heba@medcare.test ',
      phone: ' +20 100 000 1111 ',
      hired_on: '2024-02-29',
      is_active: true,
      address: {
        line1: '10 Nasr St',
        line2: 'Floor 2',
        city: 'Cairo',
        region: 'Cairo Governorate',
        postal_code: '11511',
        country_code: 'EG',
      },
    });

    const createPayload = toEmployeeCreatePayload(parsed);
    expect(createPayload.job_title).toBe('Shift Lead');
    expect(createPayload.email).toBe('heba@medcare.test');
    expect(createPayload.phone).toBe('+20 100 000 1111');

    const patchPayload = toUpdateEmployeePayload(parsed, BASE_EMPLOYEE);
    expect(patchPayload.job_title).toBe('Shift Lead');
    expect(patchPayload.email).toBe('heba@medcare.test');
    expect(patchPayload.phone).toBe('+20 100 000 1111');
  });

  it('formats local today ISO date and rejects future hired_on on createEmployeeFormSchema', () => {
    expect(getTodayIsoDate(new Date(2026, 2, 5))).toBe('2026-03-05');

    const today = getTodayIsoDate();
    const todayResult = createEmployeeFormSchema.safeParse({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-012',
      full_name: 'Today Hire',
      job_title: 'Pharmacist',
      email: '',
      phone: '',
      hired_on: today,
      is_active: true,
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        line1: '10 Nile St',
        city: 'Cairo',
      },
    });
    expect(todayResult.success).toBe(true);

    const tomorrowDate = new Date();
    tomorrowDate.setDate(tomorrowDate.getDate() + 1);
    const tomorrow = getTodayIsoDate(tomorrowDate);

    const futureResult = createEmployeeFormSchema.safeParse({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-013',
      full_name: 'Future Hire',
      job_title: 'Pharmacist',
      email: '',
      phone: '',
      hired_on: tomorrow,
      is_active: true,
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        line1: '10 Nile St',
        city: 'Cairo',
      },
    });
    expect(futureResult.success).toBe(false);
    if (!futureResult.success) {
      const hireIssues = futureResult.error.issues.filter(
        (issue) => issue.path.join('.') === 'hired_on'
      );
      expect(hireIssues).toHaveLength(1);
      expect(hireIssues[0]?.message).toBe('Hire date cannot be in the future.');
    }
  });

  it('rejects missing required fields including job_title, invalid email, and impossible calendar dates', () => {
    const result = employeeFormSchema.safeParse({
      ...DEFAULT_EMPLOYEE_FORM_VALUES,
      job_title: '   ',
      email: 'not-an-email',
      hired_on: '2025-02-29',
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        country_code: 'EGY',
      },
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      const paths = result.error.issues.map((issue) => issue.path.join('.'));
      expect(paths).toContain('branch_id');
      expect(paths).toContain('employee_no');
      expect(paths).toContain('full_name');
      expect(paths).toContain('job_title');
      expect(paths).toContain('email');
      expect(paths).toContain('hired_on');
      expect(paths).toContain('address.line1');
      expect(paths).toContain('address.city');
      expect(paths).toContain('address.country_code');
    }
  });

  it('rejects non-UUID branch_id values', () => {
    const result = employeeFormSchema.safeParse({
      ...DEFAULT_EMPLOYEE_FORM_VALUES,
      branch_id: 'not-a-uuid',
      employee_no: 'EMP-1',
      full_name: 'Test User',
      job_title: 'Pharmacist',
      hired_on: '2026-01-15',
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        line1: '10 Nile St',
        city: 'Cairo',
      },
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      const branchIssues = result.error.issues.filter(
        (issue) => issue.path.join('.') === 'branch_id'
      );
      expect(branchIssues).toHaveLength(1);
      expect(branchIssues[0]?.message).toBe(
        'Please select a valid home branch'
      );
    }
  });

  it('emits only required error when hired_on is empty and rejects malformed dates', () => {
    const emptyResult = employeeFormSchema.safeParse({
      ...DEFAULT_EMPLOYEE_FORM_VALUES,
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-1',
      full_name: 'Test User',
      job_title: 'Pharmacist',
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        line1: '10 Nile St',
        city: 'Cairo',
      },
      hired_on: '   ',
    });

    expect(emptyResult.success).toBe(false);
    if (!emptyResult.success) {
      const hireIssues = emptyResult.error.issues.filter(
        (issue) => issue.path.join('.') === 'hired_on'
      );
      expect(hireIssues).toHaveLength(1);
      expect(hireIssues[0]?.message).toBe('Hire date is required');
    }

    const badFormat = employeeFormSchema.safeParse({
      ...DEFAULT_EMPLOYEE_FORM_VALUES,
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-1',
      full_name: 'Test User',
      job_title: 'Pharmacist',
      address: {
        ...DEFAULT_EMPLOYEE_FORM_VALUES.address,
        line1: '10 Nile St',
        city: 'Cairo',
      },
      hired_on: '2026-13-01',
    });
    expect(badFormat.success).toBe(false);
  });

  it('enforces max lengths on employee_no, full_name, job_title, email, and phone', () => {
    const result = employeeFormSchema.safeParse({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'E'.repeat(31),
      full_name: 'N'.repeat(151),
      job_title: 'J'.repeat(81),
      email: `${'a'.repeat(245)}@example.com`,
      phone: '1'.repeat(31),
      hired_on: '2026-01-10',
      is_active: true,
      address: {
        line1: '10 Tahrir Sq',
        line2: '',
        city: 'Cairo',
        region: '',
        postal_code: '',
        country_code: 'EG',
      },
    });

    expect(result.success).toBe(false);
    if (!result.success) {
      const paths = result.error.issues.map((issue) => issue.path.join('.'));
      expect(paths).toContain('employee_no');
      expect(paths).toContain('full_name');
      expect(paths).toContain('job_title');
      expect(paths).toContain('email');
      expect(paths).toContain('phone');
    }
  });

  it('converts Stage 1 Employee with nullable contact fields into form values', () => {
    const employee: Employee = {
      employee_id: '11111111-3333-4111-8111-000000000009',
      organization_id: '11111111-1111-4111-8111-111111111101',
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-009',
      full_name: 'Tamer Fathy',
      email: null,
      phone: null,
      job_title: 'Dispensing Pharmacist',
      hired_on: '2025-05-01',
      is_active: false,
      address: {
        line1: '5 Corniche Rd',
        line2: null,
        city: 'Alexandria',
        region: null,
        postal_code: null,
        country_code: 'EG',
      },
      created_at: '2025-05-01T09:00:00.000Z',
      updated_at: '2025-05-01T09:00:00.000Z',
    };

    expect(employeeDtoToFormValues(employee)).toEqual({
      branch_id: VALID_BRANCH_ID,
      employee_no: 'EMP-009',
      full_name: 'Tamer Fathy',
      job_title: 'Dispensing Pharmacist',
      email: '',
      phone: '',
      hired_on: '2025-05-01',
      is_active: false,
      address: {
        line1: '5 Corniche Rd',
        line2: '',
        city: 'Alexandria',
        region: '',
        postal_code: '',
        country_code: 'EG',
      },
    });
  });
});

describe('applyEmployeeFormApiError', () => {
  it('maps 422 VALIDATION_ERROR field details via setError and returns null', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const error = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed',
        trace_id: 'trace-emp-422',
        details: [
          { field: 'branch_id', issue: 'Target branch is inactive.' },
          { field: 'job_title', issue: 'Job title is required.' },
          { field: 'email', issue: 'Email is already in use.' },
          { field: 'address.city', issue: 'Invalid city.' },
          { field: 'hired_on', issue: 'Hire date cannot be in the future.' },
          { field: 'is_active', issue: 'Active status must be a boolean.' },
        ],
      },
      422
    );

    const result = applyEmployeeFormApiError(error, setError);

    expect(result).toBeNull();
    expect(setError).toHaveBeenCalledTimes(6);
    expect(setError).toHaveBeenCalledWith('branch_id', {
      type: 'server',
      message: 'Target branch is inactive.',
    });
    expect(setError).toHaveBeenCalledWith('job_title', {
      type: 'server',
      message: 'Job title is required.',
    });
    expect(setError).toHaveBeenCalledWith('email', {
      type: 'server',
      message: 'Email is already in use.',
    });
    expect(setError).toHaveBeenCalledWith('address.city', {
      type: 'server',
      message: 'Invalid city.',
    });
    expect(setError).toHaveBeenCalledWith('hired_on', {
      type: 'server',
      message: 'Hire date cannot be in the future.',
    });
    expect(setError).toHaveBeenCalledWith('is_active', {
      type: 'server',
      message: 'Active status must be a boolean.',
    });
  });

  it('filters technical protocol fields like idempotency_key on 422 VALIDATION_ERROR', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const error = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed.',
        trace_id: 'trace-emp-422-unmapped',
        details: [
          { field: 'idempotency_key', issue: 'Key exceeds 100 characters.' },
        ],
      },
      422
    );

    const result = applyEmployeeFormApiError(error, setError);

    expect(setError).not.toHaveBeenCalled();
    expect(result).toBe('Validation failed.');
  });

  it('returns message without a trace on 409 CONFLICT even when details map to employee_no', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const error = new ApiClientError(
      {
        code: 'CONFLICT',
        message: 'Employee number "EMP-001" already exists.',
        trace_id: 'trace-emp-409',
        details: [
          {
            field: 'employee_no',
            issue: 'Employee number must be unique within the organization.',
          },
        ],
      },
      409
    );

    const result = applyEmployeeFormApiError(error, setError);

    expect(setError).toHaveBeenCalledWith('employee_no', {
      type: 'server',
      message: 'Employee number must be unique within the organization.',
    });
    expect(result).toBe('Employee number "EMP-001" already exists.');
  });

  it('sanitizes 400 MALFORMED_REQUEST without leaking protocol jargon', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const error = new ApiClientError(
      {
        code: 'MALFORMED_REQUEST',
        message: 'Request body must be a valid JSON object.',
        trace_id: 'trace-emp-400',
        details: [
          {
            field: 'Idempotency-Key',
            issue: 'The idempotency key is required.',
          },
        ],
      },
      400
    );

    const result = applyEmployeeFormApiError(error, setError);

    expect(setError).not.toHaveBeenCalled();
    expect(result).toBe(
      'The request could not be processed. Please review your entries and try again.'
    );
  });

  it('routes is_active 422 to banner on create mode so it is not silently swallowed (IDN-03)', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const error = new ApiClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Validation failed.',
        details: [{ field: 'is_active', issue: 'Active flag invalid.' }],
      },
      422
    );

    const result = applyEmployeeFormApiError(error, setError, {
      isEdit: false,
    });

    expect(setError).not.toHaveBeenCalled();
    expect(result).toBe('Validation failed. Active flag invalid.');
  });

  it('maps duplicate employee_no 409 CONFLICT to employee_no on create and branch_id on transfer (IDN-13)', () => {
    const createSetError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const conflict = new ApiClientError(
      {
        code: 'CONFLICT',
        message: 'An employee with this number already exists in this branch.',
        details: [],
      },
      409
    );

    applyEmployeeFormApiError(conflict, createSetError, { isEdit: false });
    expect(createSetError).toHaveBeenCalledWith('employee_no', {
      type: 'server',
      message: 'An employee with this number already exists in this branch.',
    });

    const editSetError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    applyEmployeeFormApiError(conflict, editSetError, { isEdit: true });
    expect(editSetError).toHaveBeenCalledWith('branch_id', {
      type: 'server',
      message:
        'An employee with this number already exists in the selected branch.',
    });

    const concurrencySetError = vi.fn<UseFormSetError<EmployeeFormValues>>();
    const concurrency = new ApiClientError(
      {
        code: 'CONFLICT',
        message:
          'The request conflicted with a concurrent transaction. Please retry.',
        details: [],
      },
      409
    );
    const concurrencyMsg = applyEmployeeFormApiError(
      concurrency,
      concurrencySetError,
      { isEdit: false }
    );
    expect(concurrencySetError).not.toHaveBeenCalled();
    expect(concurrencyMsg).toContain('concurrent transaction');
  });

  it('distinguishes IDEMPOTENCY_MISMATCH, BranchLocal 404, entity 404, FORBIDDEN_BRANCH, and Org-Admin deactivation FORBIDDEN (IDN-10, IDN-11, IDN-12, IDN-14)', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();

    const idempotencyFeedback = buildEmployeeFormErrorFeedback(
      new ApiClientError(
        {
          code: 'IDEMPOTENCY_MISMATCH',
          message:
            'The operation was previously submitted with a different payload. Idempotency key mismatch.',
          details: [],
        },
        409
      ),
      setError,
      { isEdit: false }
    );
    expect(idempotencyFeedback?.title).toBe('Conflicting submission');
    expect(idempotencyFeedback?.message).not.toMatch(/idempotency/i);
    expect(idempotencyFeedback?.isRetryable).toBe(false);

    const runtime404 = buildEmployeeFormErrorFeedback(
      new ApiClientError(
        {
          code: 'NOT_FOUND',
          message:
            'Cloud-only endpoints are not available on the BranchLocal runtime.',
          details: [],
        },
        404
      ),
      setError,
      { isEdit: true }
    );
    expect(runtime404?.title).toBe('Central Office required');
    expect(runtime404?.message).toMatch(/Central Office \(Cloud\)/i);

    const entity404 = buildEmployeeFormErrorFeedback(
      new ApiClientError(
        {
          code: 'NOT_FOUND',
          message: 'The requested resource could not be found.',
          details: [],
        },
        404
      ),
      setError,
      { isEdit: false }
    );
    expect(entity404?.title).toBe('Branch not found');
    expect(entity404?.message).toMatch(/home branch/i);

    const forbiddenBranch = formatEmployeeActionError(
      new ApiClientError(
        {
          code: 'FORBIDDEN_BRANCH',
          message:
            'You are not authorized to access or perform operations on this branch.',
          details: [],
        },
        403
      ),
      'Unable to update employee.'
    );
    expect(forbiddenBranch.title).toBe('Branch access restricted');
    expect(forbiddenBranch.isRetryable).toBe(false);

    const deactivateOrgAdmin = formatEmployeeActionError(
      new ApiClientError(
        {
          code: 'FORBIDDEN',
          message:
            'You do not have the required permissions to perform this action.',
          details: [],
        },
        403
      ),
      'Unable to deactivate employee.',
      { isDeactivating: true }
    );
    expect(deactivateOrgAdmin.title).toBe('Access denied');
    expect(deactivateOrgAdmin.message).toMatch(/organization-wide Admin/i);

    const action422 = formatEmployeeActionError(
      new ApiClientError(
        {
          code: 'VALIDATION_ERROR',
          message: 'One or more validation errors occurred.',
          details: [
            { field: 'idempotency_key', issue: 'IdempotencyKey too long.' },
            { field: 'branch_id', issue: 'Target branch is inactive.' },
          ],
        },
        422
      ),
      'Unable to update employee.'
    );
    expect(action422.message).toContain('Target branch is inactive.');
    expect(action422.message).not.toContain('IdempotencyKey');
  });

  it('returns fallback message for non-ApiClientError failures', () => {
    const setError = vi.fn<UseFormSetError<EmployeeFormValues>>();

    expect(applyEmployeeFormApiError(new Error('Network down'), setError)).toBe(
      'Unable to save employee. Please try again.'
    );
    expect(setError).not.toHaveBeenCalled();
  });
});
