import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import {
  type ErrorFeedback,
  errorFeedback,
  formatApiErrorMessage,
} from '../../../lib/api/errorFormatting';
import { useState } from 'react';
import { ShieldAlert } from 'lucide-react';
import { toast } from '../../../lib/toast';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { useAuth } from '../../../hooks/useAuth';
import type { User } from '../../../types/api';
import { useRevokeUserSessionsMutation } from '../hooks/useUsers';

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
      const message = formatApiErrorMessage(
        error,
        'Unable to revoke active sessions. Please try again.'
      );
      setSubmitError(errorFeedback(error, message));
    }
  };

  return (
    <Modal
      size="sm"
      open
      onClose={handleClose}
      eyebrow="Security action"
      title={`Revoke sessions for ${user.username}`}
      icon={<ShieldAlert className="h-4 w-4" />}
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
        <ErrorAlert title="Could not revoke sessions" error={submitError} />

        <Alert variant="warning" title="Force sign-out across devices">
          Revoking active sessions immediately invalidates all refresh tokens
          for <span className="font-sans font-semibold">{user.username}</span>{' '}
          and forces sign-out across all signed-in devices.
        </Alert>
      </div>
    </Modal>
  );
}
