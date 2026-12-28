import { zodResolver } from '@hookform/resolvers/zod';
import { CheckCircle2 } from 'lucide-react';
import { useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Select } from '../components/ui/Select';
import { Textarea } from '../components/ui/Textarea';
import { ApiClientError } from '../lib/api/client';
import {
  formatApiErrorText,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  type ErrorFeedback,
} from '../lib/api/errorFormatting';
import { createIdempotencyKey } from '../lib/api/idempotency';
import { useResolveSyncReconciliationMutation } from '../lib/api/useLocalNode';
import { toast } from '../lib/toast';
import {
  RESOLUTION_NOTE_OPTIONS,
  RESOLUTION_STATUS_OPTIONS,
  SYNC_MAX_REASON_LENGTH,
  SYNC_OTHER_SENTINEL,
  formatSyncAdminMutationError,
  resolveReasonValue,
  resolveReconciliationFormSchema,
  type ResolveReconciliationFormValues,
} from './syncAdminSchemas';

export interface SyncReconciliationResolveFormProps {
  reconciliationId: string;
  onResolved: () => void;
  onCancel: () => void;
}

export function SyncReconciliationResolveForm({
  reconciliationId,
  onResolved,
  onCancel,
}: SyncReconciliationResolveFormProps) {
  const resolveMutation = useResolveSyncReconciliationMutation();
  const [error, setError] = useState<ErrorFeedback | null>(null);
  const attemptRef = useRef<{ signature: string; key: string } | null>(null);
  const {
    control,
    register,
    handleSubmit,
    setValue,
    setError: setFieldError,
    reset,
    formState: { errors },
  } = useForm<ResolveReconciliationFormValues>({
    resolver: zodResolver(resolveReconciliationFormSchema),
    mode: 'onTouched',
    defaultValues: {
      status: 'RESOLVED_ADJUSTED',
      note_choice: '',
      custom_note: '',
    },
  });
  const noteChoice = useWatch({ control, name: 'note_choice' });
  const isOther = noteChoice === SYNC_OTHER_SENTINEL;
  const busy = resolveMutation.isPending;

  const onSubmit = async (values: ResolveReconciliationFormValues) => {
    if (busy) return;
    const note = resolveReasonValue(values.note_choice, values.custom_note);
    const sig = JSON.stringify([reconciliationId, values.status, note]);
    if (attemptRef.current?.signature !== sig)
      attemptRef.current = { signature: sig, key: createIdempotencyKey() };
    setError(null);
    try {
      await resolveMutation.mutateAsync({
        reconciliationId,
        payload: { status: values.status, note },
        idempotencyKey: attemptRef.current.key,
      });
      attemptRef.current = null;
      toast.success('Reconciliation marked as resolved.');
      reset();
      onResolved();
    } catch (err: unknown) {
      const unmappedIssues: string[] = [];
      if (err instanceof ApiClientError && err.details?.length) {
        for (const d of err.details) {
          const field = normalizeWireFieldPath(d.field);
          if (field === 'note')
            setFieldError(isOther ? 'custom_note' : 'note_choice', {
              type: 'server',
              message: formatApiErrorText(d.issue),
            });
          else if (field === 'status')
            setFieldError('status', {
              type: 'server',
              message: formatApiErrorText(d.issue),
            });
          else if (!isTechnicalProtocolField(field)) {
            const cleaned = formatApiErrorText(d.issue, '').trim();
            if (cleaned) unmappedIssues.push(cleaned);
          }
        }
      }
      setError(
        formatSyncAdminMutationError(err, {
          action: 'resolve',
          defaultTitle: 'Resolution failed',
          fallbackMessage: 'Unable to resolve reconciliation record.',
          unmappedIssues,
        })
      );
    }
  };

  return (
    <form
      className="border-border bg-background/60 mt-3 flex flex-col gap-3 rounded-md border p-3"
      onSubmit={(event) => void handleSubmit(onSubmit)(event)}
      noValidate
    >
      {error ? (
        <Alert
          variant="danger"
          title={error.title ?? 'Resolution failed'}
          supportRef={error.supportRef}
        >
          {error.message}
        </Alert>
      ) : null}
      <div className="grid gap-3 sm:grid-cols-2">
        <Select
          label="Resolution outcome"
          options={RESOLUTION_STATUS_OPTIONS}
          disabled={busy}
          error={errors.status?.message}
          {...register('status')}
        />
        <Select
          label="Resolution note"
          options={RESOLUTION_NOTE_OPTIONS}
          disabled={busy}
          error={errors.note_choice?.message}
          {...register('note_choice', {
            onChange: (event: { target: { value: string } }) => {
              if (event.target.value !== SYNC_OTHER_SENTINEL) {
                setValue('custom_note', '', { shouldValidate: true });
              }
            },
          })}
        />
      </div>
      {isOther ? (
        <Textarea
          label="Custom resolution note"
          placeholder="Document the manual check or adjustment performed (3–500 characters)."
          rows={2}
          maxLength={SYNC_MAX_REASON_LENGTH}
          disabled={busy}
          error={errors.custom_note?.message}
          {...register('custom_note')}
        />
      ) : null}
      <div className="flex justify-end gap-2">
        <Button
          variant="secondary"
          size="sm"
          disabled={busy}
          onClick={onCancel}
        >
          Cancel
        </Button>
        <Button
          type="submit"
          size="sm"
          isLoading={busy}
          disabled={busy}
          leadingIcon={
            <CheckCircle2 className="h-3.5 w-3.5" aria-hidden="true" />
          }
        >
          Confirm Resolution
        </Button>
      </div>
    </form>
  );
}
