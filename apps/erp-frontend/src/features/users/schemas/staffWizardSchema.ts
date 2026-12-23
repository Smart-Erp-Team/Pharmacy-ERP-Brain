import { z } from 'zod';
import { getTodayLocalIsoDate } from '../../../lib/dateUtils';
import {
  addressSchema,
  DEFAULT_ADDRESS_VALUES,
} from '../../../lib/schemas/addressSchema';
import { ApiClientError } from '../../../lib/api/client';
import {
  formatApiErrorText,
  formatErrorWithUnmappedDetails,
} from '../../../lib/api/errorFormatting';
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import {
  BRANCH_SCOPES,
  MAX_USERNAME_LENGTH,
  MIN_PASSWORD_LENGTH,
  USER_ROLES,
  normalizeBranchIds,
} from './userSchema';
import type { UserRole } from '../../../types/api';

const UPPER_CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ';
const LOWER_CHARS = 'abcdefghijkmnopqrstuvwxyz';
const DIGIT_CHARS = '23456789';
const SYMBOL_CHARS = '!@#$%^&*-_=+';
const ALL_CHARS = UPPER_CHARS + LOWER_CHARS + DIGIT_CHARS + SYMBOL_CHARS;

function randomIndex(max: number): number {
  const buf = new Uint32Array(1);
  crypto.getRandomValues(buf);
  return (buf[0] ?? 0) % max;
}

/**
 * Cryptographically strong 16-character password generator using
 * `crypto.getRandomValues()` (never `Math.random()`).
 */
export function generateStrongPassword(length = 16): string {
  const target = Math.max(MIN_PASSWORD_LENGTH, length);
  const chars: string[] = [
    UPPER_CHARS[randomIndex(UPPER_CHARS.length)] ?? 'A',
    LOWER_CHARS[randomIndex(LOWER_CHARS.length)] ?? 'a',
    DIGIT_CHARS[randomIndex(DIGIT_CHARS.length)] ?? '2',
    SYMBOL_CHARS[randomIndex(SYMBOL_CHARS.length)] ?? '!',
  ];
  while (chars.length < target) {
    chars.push(ALL_CHARS[randomIndex(ALL_CHARS.length)] ?? 'x');
  }
  for (let i = chars.length - 1; i > 0; i--) {
    const j = randomIndex(i + 1);
    const tmp = chars[i];
    chars[i] = chars[j] ?? 'x';
    chars[j] = tmp ?? 'x';
  }
  return chars.join('');
}

/** Generates a collision-resistant employee number suffix using crypto RNG. */
export function suggestEmployeeNo(): string {
  const buf = new Uint16Array(1);
  crypto.getRandomValues(buf);
  const suffix = String(1000 + ((buf[0] ?? 0) % 9000));
  return `EMP-${suffix}`;
}

export function getDefaultJobTitleForRole(role: UserRole): string {
  switch (role) {
    case 'Admin':
      return 'Branch Manager';
    case 'Pharmacist':
      return 'Pharmacist';
    case 'Cashier':
      return 'Cashier';
    default: {
      const exhaustive: never = role;
      return exhaustive;
    }
  }
}

export function isEmployeeAlreadyLinkedConflict(message: string): boolean {
  return message.toLowerCase().includes('already has a user account');
}

function isValidIsoDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const [y, m, d] = value.split('-').map(Number);
  const parsed = new Date(Date.UTC(y, m - 1, d));
  return (
    parsed.getUTCFullYear() === y &&
    parsed.getUTCMonth() === m - 1 &&
    parsed.getUTCDate() === d
  );
}

const optionalEmailSchema = z
  .string()
  .trim()
  .max(254, 'Email must be at most 254 characters')
  .refine(
    (value) => value === '' || z.string().email().safeParse(value).success,
    'Please enter a valid email address'
  );

export const staffProfileStepSchema = z
  .object({
    full_name: z
      .string()
      .trim()
      .min(1, 'Full name is required')
      .max(150, 'Full name must be at most 150 characters'),
    role: z.enum(USER_ROLES),
    job_title: z
      .string()
      .trim()
      .min(1, 'Job title is required')
      .max(80, 'Job title must be at most 80 characters'),
    branch_id: z.string().trim().min(1, 'Primary branch is required'),
    employee_no: z
      .string()
      .trim()
      .min(1, 'Employee number is required')
      .max(30, 'Employee number must be at most 30 characters'),
    hired_on: z
      .string()
      .trim()
      .min(1, 'Hire date is required')
      .refine(isValidIsoDate, 'Hire date must be a valid YYYY-MM-DD date'),
    phone: z
      .string()
      .trim()
      .max(30, 'Phone number must be at most 30 characters'),
    email: optionalEmailSchema,
    address: addressSchema,
    setup_login: z.boolean(),
  })
  .superRefine((values, ctx) => {
    const hiredOn = values.hired_on.trim();
    if (isValidIsoDate(hiredOn) && hiredOn > getTodayLocalIsoDate()) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['hired_on'],
        message: 'Hire date cannot be in the future.',
      });
    }
  });

export type StaffProfileStepValues = z.infer<typeof staffProfileStepSchema>;

export function buildDefaultStaffProfileValues(
  defaultBranchId: string
): StaffProfileStepValues {
  return {
    full_name: '',
    role: 'Pharmacist',
    job_title: getDefaultJobTitleForRole('Pharmacist'),
    branch_id: defaultBranchId,
    employee_no: suggestEmployeeNo(),
    hired_on: getTodayLocalIsoDate(),
    phone: '',
    email: '',
    address: { ...DEFAULT_ADDRESS_VALUES },
    setup_login: true,
  };
}

export const staffLoginStepSchema = z
  .object({
    username: z
      .string()
      .trim()
      .min(1, 'Username is required')
      .max(
        MAX_USERNAME_LENGTH,
        `Username must be at most ${MAX_USERNAME_LENGTH} characters`
      ),
    password: z
      .string()
      .min(
        MIN_PASSWORD_LENGTH,
        `Password must be at least ${MIN_PASSWORD_LENGTH} characters`
      )
      .refine((v) => v.trim().length > 0, {
        message: 'Password cannot be whitespace only',
      }),
    role: z.enum(USER_ROLES),
    branch_scope: z.enum(BRANCH_SCOPES),
    branch_ids: z.array(z.string()),
  })
  .superRefine((values, ctx) => {
    if (values.role !== 'Admin' && values.branch_scope !== 'ASSIGNED') {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['branch_scope'],
        message: 'Only Admin accounts can access all branches',
      });
    }
    if (
      values.branch_scope === 'ASSIGNED' &&
      normalizeBranchIds(values.branch_ids).length === 0
    ) {
      ctx.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['branch_ids'],
        message: 'Select at least one branch',
      });
    }
  });

export type StaffLoginStepValues = z.infer<typeof staffLoginStepSchema>;

const PROFILE_FIELDS = new Set<string>([
  'branch_id',
  'employee_no',
  'full_name',
  'job_title',
  'email',
  'phone',
  'hired_on',
  'address.line1',
  'address.line2',
  'address.city',
  'address.region',
  'address.postal_code',
  'address.country_code',
]);

function mapWizardApiError<T extends FieldValues>(
  error: unknown,
  fallback: string,
  allowedFields: ReadonlySet<string>,
  setError: UseFormSetError<T>
): string | null {
  if (!(error instanceof ApiClientError)) return fallback;
  let mapped = false;
  const unmapped: string[] = [];
  for (const detail of error.details) {
    const field = detail.field === 'address' ? 'address.line1' : detail.field;
    if (field && allowedFields.has(field)) {
      setError(field as Path<T>, {
        type: 'server',
        message: formatApiErrorText(detail.issue),
      });
      mapped = true;
    } else {
      unmapped.push(detail.issue);
    }
  }
  const requiresBanner =
    error.status === 409 ||
    error.status === 400 ||
    error.status === 403 ||
    (error.status !== undefined && error.status >= 500);
  if (!mapped || unmapped.length > 0 || requiresBanner) {
    return formatErrorWithUnmappedDetails(error, fallback, unmapped);
  }
  return null;
}

export function applyStaffProfileApiError(
  error: unknown,
  setError: UseFormSetError<StaffProfileStepValues>
): string | null {
  return mapWizardApiError(
    error,
    'Unable to save staff profile. Please try again.',
    PROFILE_FIELDS,
    setError
  );
}

const LOGIN_FIELDS = new Set<string>([
  'username',
  'password',
  'role',
  'branch_scope',
  'branch_ids',
]);

export function applyStaffLoginApiError(
  error: unknown,
  setError: UseFormSetError<StaffLoginStepValues>
): string | null {
  return mapWizardApiError(
    error,
    'Unable to create login account. Please try again.',
    LOGIN_FIELDS,
    setError
  );
}
