import { zodResolver } from '@hookform/resolvers/zod';
import { RefreshCw } from 'lucide-react';
import { useRef, useState } from 'react';
import { useForm } from 'react-hook-form';
import { z } from 'zod';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { Modal } from '../components/ui/Modal';
import { Textarea } from '../components/ui/Textarea';
import {
  errorFeedback,
  formatApiErrorMessage,
  type ErrorFeedback,
} from '../lib/api/errorFormatting';
import { createIdempotencyKey } from '../lib/api/idempotency';
import { useRetrySyncOperationMutation } from '../lib/api/useLocalNode';
import type { SyncOperationResultDto } from '../types/api';
import { RetrySyncOutcomeAlert } from './RetrySyncOutcomeAlert';

const retrySyncSchema = z.object({
  operation_id: z.string().trim().pipe(z.guid('Enter a valid operation UUID.')),
  reason: z
    .string()
    .trim()
    .min(3, 'Reason must be at least 3 characters.')
    .max(500, 'Reason must be at most 500 characters.'),
});

type RetrySyncFormValues = z.infer<typeof retrySyncSchema>;

export interface RetrySyncConflictModalProps {
  open: boolean;
  onClose: () => void;
}

export function RetrySyncConflictModal({
  open,
  onClose,
}: RetrySyncConflictModalProps) {
  const retryMutation = useRetrySyncOperationMutation();
  const [error, setError] = useState<ErrorFeedback | null>(null);
  const [result, setResult] = useState<SyncOperationResultDto | null>(null);
  const attemptRef = useRef<{ signature: string; key: string } | null>(null);
  const {
    register,
    handleSubmit,
    reset,
    formState: { errors },
  } = useForm<RetrySyncFormValues>({
    resolver: zodResolver(retrySyncSchema),
    mode: 'onTouched',
    defaultValues: { operation_id: '', reason: '' },
  });

  const busy = retryMutation.isPending;

  const handleClose = () => {
    if (busy) return;
    setError(null);
    setResult(null);
    attemptRef.current = null;
    reset();
    onClose();
  };

  const onSubmit = async (values: RetrySyncFormValues) => {
    if (busy) return;
    const signature = JSON.stringify([values.operation_id, values.reason]);
    if (attemptRef.current?.signature !== signature) {
      attemptRef.current = { signature, key: createIdempotencyKey() };
    }
    setError(null);
    setResult(null);
    try {
      const response = await retryMutation.mutateAsync({
        operationId: values.operation_id,
        payload: { reason: values.reason },
        idempotencyKey: attemptRef.current.key,
      });
      attemptRef.current = null;
      setResult(response);
    } catch (err: unknown) {
      setError(
        errorFeedback(
          err,
          formatApiErrorMessage(err, 'Unable to retry the sync operation.')
        )
      );
    }
  };

  return (
    <Modal
      open={open}
      size="md"
      closeDisabled={busy}
      onClose={handleClose}
      eyebrow="Cloud Sync Admin"
      title="Retry Sync Conflict"
      icon={<RefreshCw className="h-4 w-4" aria-hidden="true" />}
      footer={
        <>
          <Button variant="secondary" disabled={busy} onClick={handleClose}>
            Close
          </Button>
          <Button
            type="submit"
            form="retry-sync-conflict-form"
            isLoading={busy}
            disabled={busy}
          >
            Retry Operation
          </Button>
        </>
      }
    >
      <form
        id="retry-sync-conflict-form"
        className="flex flex-col gap-4"
        onSubmit={(event) => void handleSubmit(onSubmit)(event)}
        noValidate
      >
        <p className="text-body-sm text-text-secondary">
          Reprocesses the immutable stored payload for a head-of-line conflicted
          sync inbox entry at <code>last_applied_sequence + 1</code>.
        </p>
        {error ? (
          <Alert
            variant="danger"
            title="Retry failed"
            supportRef={error.supportRef}
          >
            {error.message}
          </Alert>
        ) : null}
        {result ? <RetrySyncOutcomeAlert result={result} /> : null}
        <Input
          label="Operation ID (UUID)"
          placeholder="00000000-0000-0000-0000-000000000000"
          autoComplete="off"
          disabled={busy}
          error={errors.operation_id?.message}
          {...register('operation_id')}
        />
        <Textarea
          label="Retry reason"
          placeholder="Explain why this conflicted operation should be reprocessed (3–500 characters)."
          rows={3}
          maxLength={500}
          disabled={busy}
          error={errors.reason?.message}
          {...register('reason')}
        />
      </form>
    </Modal>
  );
}
