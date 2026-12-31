import { useState } from 'react';
import { type UseFormReturn, useWatch } from 'react-hook-form';
import type { Branch } from '../../../features/branches';
import { isUserRole } from '../../../lib/api/normalizers';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { addressDtoToFormValues } from '../../../lib/schemas/addressSchema';
import {
  getDefaultJobTitleForRole,
  type StaffProfileStepValues,
} from '../schemas/staffWizardSchema';
import { USER_ROLES } from '../schemas/userSchema';

export function useAddStaffProfileStep({
  form,
  branches,
  isOrgAdmin,
  allowedBranchIds,
  jobTitleEdited,
}: {
  form: UseFormReturn<StaffProfileStepValues>;
  branches: readonly Branch[];
  isOrgAdmin: boolean;
  allowedBranchIds: readonly string[];
  jobTitleEdited: boolean;
}) {
  const [useBranchAddress, setUseBranchAddress] = useState(false);
  const selectedBranchId = useWatch({
    control: form.control,
    name: 'branch_id',
  });
  const allowedSet = isOrgAdmin ? null : new Set(allowedBranchIds);
  const activeBranches = branches.filter(
    (b) => b.is_active && (allowedSet === null || allowedSet.has(b.branch_id))
  );
  const selectedBranch = activeBranches.find(
    (b) => b.branch_id === selectedBranchId
  );
  const roleOptions = (
    isOrgAdmin ? USER_ROLES : USER_ROLES.filter((r) => r !== 'Admin')
  ).map((role) => ({ value: role, label: role }));
  const branchOptions = [
    ...(activeBranches.length > 1
      ? [{ value: '', label: 'Select branch' }]
      : []),
    ...activeBranches.map((b) => ({
      value: b.branch_id,
      label: formatBranchLabel(b),
    })),
  ];

  const handleRoleChange = (
    nextValue: string,
    onFieldChange: (value: string) => void
  ) => {
    if (!isUserRole(nextValue)) return;
    onFieldChange(nextValue);
    if (!jobTitleEdited) {
      form.setValue('job_title', getDefaultJobTitleForRole(nextValue), {
        shouldDirty: true,
      });
    }
  };

  const handleBranchChange = (nextBranchId: string) => {
    const next = activeBranches.find((b) => b.branch_id === nextBranchId);
    if (useBranchAddress && next) {
      form.setValue('address', addressDtoToFormValues(next.address), {
        shouldDirty: true,
        shouldValidate: true,
      });
    }
  };

  return {
    useBranchAddress,
    setUseBranchAddress,
    activeBranches,
    selectedBranch,
    roleOptions,
    branchOptions,
    handleRoleChange,
    handleBranchChange,
  };
}
