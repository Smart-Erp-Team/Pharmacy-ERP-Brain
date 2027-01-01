import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Modal } from '../../../components/ui/Modal';
import type { Branch } from '../../../types/api';
import { useBranchForm } from '../hooks/useBranchForm';
import { BranchFormFields } from './BranchFormFields';

export interface BranchFormModalProps {
  open: boolean;
  branch: Branch | null;
  canToggleStatus?: boolean;
  onClose: () => void;
}

function BranchFormModalContent({
  branch,
  canToggleStatus = true,
  onClose,
}: Omit<BranchFormModalProps, 'open'>) {
  const form = useBranchForm({ branch, canToggleStatus, onClose });

  return (
    <Modal
      size="lg"
      open
      closeDisabled={form.isPending}
      onClose={form.handleClose}
      eyebrow={form.isEdit ? 'Branch directory' : 'New branch'}
      title={branch ? `Edit ${branch.name}` : 'Add branch'}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={form.handleClose}
            disabled={form.isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={form.formId}
            disabled={form.isPending || (form.isEdit && !form.isDirty)}
            isLoading={form.isPending}
          >
            {form.isEdit ? 'Save changes' : 'Create branch'}
          </Button>
        </>
      }
    >
      <form
        id={form.formId}
        onSubmit={form.onSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={form.submitError?.title ?? 'Could not save branch'}
          error={form.submitError}
        />

        {!form.isEdit ? (
          <Alert variant="info">
            Automatically sets up default shelf and storage areas for this
            branch.
          </Alert>
        ) : null}

        <BranchFormFields
          isEdit={form.isEdit}
          canToggleStatus={canToggleStatus}
          disabled={form.isPending}
          register={form.register}
          control={form.control}
          errors={form.errors}
        />
      </form>
    </Modal>
  );
}

export function BranchFormModal({ open, ...props }: BranchFormModalProps) {
  if (!open) return null;
  return (
    <BranchFormModalContent key={props.branch?.branch_id ?? 'new'} {...props} />
  );
}
