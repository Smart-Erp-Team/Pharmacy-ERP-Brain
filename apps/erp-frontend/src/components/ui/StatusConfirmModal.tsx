import { RotateCcw, TriangleAlert } from 'lucide-react';
import type { ErrorFeedback } from '../../lib/api/errorFormatting';
import { Alert } from './Alert';
import { Button } from './Button';
import { ErrorAlert } from './ErrorAlert';
import { Modal } from './Modal';

export type StatusConfirmMode = 'deactivate' | 'restore';

export interface StatusConfirmModalProps {
  readonly open: boolean;
  readonly mode: StatusConfirmMode;
  readonly entityType: string;
  readonly entityName: string;
  readonly description?: string;
  readonly warningTitle?: string;
  readonly warningMessage?: string;
  readonly confirmLabel?: string;
  readonly isPending: boolean;
  readonly error?: ErrorFeedback | null;
  readonly onCancel: () => void;
  readonly onConfirm: () => void;
}

/**
 * Shared lightweight confirmation modal for safe soft-delete (`Deactivate`)
 * and reactivation (`Restore`) actions across catalog and management tables.
 */
export function StatusConfirmModal({
  open,
  mode,
  entityType,
  entityName,
  description,
  warningTitle,
  warningMessage,
  confirmLabel,
  isPending,
  error = null,
  onCancel,
  onConfirm,
}: StatusConfirmModalProps) {
  if (!open) {
    return null;
  }

  const isDeactivate = mode === 'deactivate';
  const defaultTitle = isDeactivate
    ? `Deactivate ${entityName}`
    : `Restore ${entityName}`;
  const defaultEyebrow = isDeactivate
    ? 'Confirm deactivation'
    : 'Confirm restore';
  const defaultConfirmLabel =
    confirmLabel ??
    (isDeactivate ? `Deactivate ${entityType}` : `Restore ${entityType}`);
  const defaultDescription = isDeactivate
    ? `Mark "${entityName}" as inactive? Existing records are preserved and you can restore it at any time.`
    : `Restore "${entityName}" to active status so it becomes available for normal operations again?`;

  const handleClose = () => {
    if (!isPending) {
      onCancel();
    }
  };

  return (
    <Modal
      size="sm"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow={defaultEyebrow}
      title={defaultTitle}
      icon={
        isDeactivate ? (
          <TriangleAlert className="h-4 w-4" aria-hidden="true" />
        ) : (
          <RotateCcw className="h-4 w-4" aria-hidden="true" />
        )
      }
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
            variant={isDeactivate ? 'danger' : 'primary'}
            onClick={onConfirm}
            disabled={isPending}
            isLoading={isPending}
          >
            {defaultConfirmLabel}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        <ErrorAlert
          title={
            error?.title ??
            (isDeactivate
              ? `Could not deactivate ${entityType}`
              : `Could not restore ${entityType}`)
          }
          error={error}
        />

        <p className="text-body text-text-secondary">
          {description ?? defaultDescription}
        </p>

        {warningMessage ? (
          <Alert variant="warning" title={warningTitle}>
            {warningMessage}
          </Alert>
        ) : null}
      </div>
    </Modal>
  );
}
