/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { Table, TableBody } from '../../../components/ui/Table';
import type { Employee } from '../../../types/api';
import { EmployeeTableRow } from './EmployeeTableRow';

afterEach(() => {
  cleanup();
});

const BASE_EMPLOYEE: Employee = {
  employee_id: 'emp-1',
  organization_id: 'org-1',
  branch_id: 'branch-1',
  employee_no: 'EMP-001',
  full_name: 'Nadia Hassan',
  job_title: 'Pharmacist',
  email: 'nadia@medcare.test',
  phone: '+201001112222',
  hired_on: '2026-01-10',
  is_active: true,
  address: {
    line1: '10 Tahrir St',
    line2: null,
    city: 'Cairo',
    region: null,
    postal_code: null,
    country_code: 'EG',
  },
  created_at: '2026-01-10T08:00:00+00:00',
  updated_at: '2026-01-10T08:00:00+00:00',
};

describe('EmployeeTableRow login action alignment', () => {
  it('renders Has login and Create Login in uniform fixed-width action slots beside Edit', () => {
    render(
      <Table>
        <TableBody>
          <EmployeeTableRow
            employee={BASE_EMPLOYEE}
            branchLabel="MED-DT"
            isToggling={false}
            canWrite
            hasLogin
            onEdit={vi.fn()}
            onCreateLogin={vi.fn()}
            onToggleActive={vi.fn()}
          />
          <EmployeeTableRow
            employee={{
              ...BASE_EMPLOYEE,
              employee_id: 'emp-2',
              employee_no: 'EMP-002',
            }}
            branchLabel="MED-DT"
            isToggling={false}
            canWrite
            hasLogin={false}
            onEdit={vi.fn()}
            onCreateLogin={vi.fn()}
            onToggleActive={vi.fn()}
          />
          <EmployeeTableRow
            employee={{
              ...BASE_EMPLOYEE,
              employee_id: 'emp-3',
              employee_no: 'EMP-003',
              is_active: false,
            }}
            branchLabel="MED-DT"
            isToggling={false}
            canWrite
            hasLogin={false}
            onEdit={vi.fn()}
            onCreateLogin={vi.fn()}
            onToggleActive={vi.fn()}
          />
        </TableBody>
      </Table>
    );

    const hasLogin = screen.getByText('Has login');
    const createLogin = screen.getByRole('button', { name: 'Create Login' });
    expect(hasLogin.parentElement?.className).toContain('w-[112px]');
    expect(createLogin.parentElement?.className).toContain('w-[112px]');
    expect(screen.getAllByRole('button', { name: 'Edit' })).toHaveLength(3);
    expect(screen.getAllByText('10 Jan 2026')).toHaveLength(3);
    expect(screen.getAllByTitle('Pharmacist')).toHaveLength(3);
    expect(screen.getAllByTitle('MED-DT')).toHaveLength(3);
  });
});
