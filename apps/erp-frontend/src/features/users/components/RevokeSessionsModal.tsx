import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { useState } from 'react';
import { ShieldAlert } from 'lucide-react';
import { toast } from '../../../lib/toast';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { useAuth } from '../../../hooks/useAuth';
import type { User } from '../../../types/api';
import { useRevokeUserSessionsMutation } from '../hooks/useUsers';
import { formatUserActionError } from '../schemas/userErrorMapper';

export interface RevokeSessionsModalProps {
  user: User | null;
  onClose: () => void;
}

export function RevokeSessionsModal({
  user,
  onClose,
}: RevokeSessionsModalProps) {
  const { currentUser } = useAuth();
  const revokeMutation = useRevokeUserSessionsMutation();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  if (!user) {
    return null;
  }

  const isSelf = currentUser?.user_id === user.user_id;
  const isPending = revokeMutation.isPending;

  const handleClose = () => {
    if (isPending) {
      return;
    }
    setSubmitError(null);
    onClose();
  };

  const handleConfirm = async () => {
    if (isPending || isSelf) {
      return;
    }
    setSubmitError(null);
    try {
      await revokeMutation.mutateAsync({ userId: user.user_id });
      toast.success(`Active sessions revoked for ${user.username}`);
      onClose();
    } catch (error) {
      setSubmitError(
        formatUserActionError(
          error,
          'Unable to revoke active sessions. Please try again.',
          'Could not revoke sessions'
        )
      );
    }
  };

  return (
    <Modal
      size="sm"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow="Security action"
      title={`Sign out ${user.username} on all devices`}
      icon={<ShieldAlert className="h-4 w-4" aria-hidden="true" />}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={handleClose}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            variant="danger"
            onClick={() => {
              void handleConfirm();
            }}
            disabled={isPending || isSelf}
            isLoading={isPending}
          >
            Revoke sessions
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        <ErrorAlert
          title={submitError?.title ?? 'Could not revoke sessions'}
          error={submitError}
        />

        <div className="border-border bg-background/60 flex items-center justify-between gap-3 rounded-md border px-3.5 py-2.5">
          <span className="text-caption text-text-muted font-medium">
            Target account
          </span>
          <span className="text-body-sm text-text font-semibold">
            {user.username}
          </span>
        </div>

        <Alert variant="warning" title="Sign out all devices">
          Immediately signs this person out on all devices.
        </Alert>
      </div>
    </Modal>
  );
}
