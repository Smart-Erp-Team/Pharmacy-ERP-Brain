import { zodResolver } from '@hookform/resolvers/zod';
import { RefreshCw } from 'lucide-react';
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
import { useRetrySyncOperationMutation } from '../lib/api/useLocalNode';
import type { SyncOperationResultDto } from '../types/api';
import {
  RETRY_REASON_OPTIONS,
  SYNC_MAX_REASON_LENGTH,
  SYNC_OTHER_SENTINEL,
  formatSyncAdminMutationError,
  resolveReasonValue,
  retrySyncFormSchema,
  type RetrySyncFormValues,
} from './syncAdminSchemas';

export interface SyncRetryFormProps {
  operationId: string;
  onRetried: (result: SyncOperationResultDto) => void;
}

export function SyncRetryForm({ operationId, onRetried }: SyncRetryFormProps) {
  const retryMutation = useRetrySyncOperationMutation();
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
  } = useForm<RetrySyncFormValues>({
    resolver: zodResolver(retrySyncFormSchema),
    mode: 'onTouched',
    defaultValues: { reason_choice: '', custom_reason: '' },
  });
  const reasonChoice = useWatch({ control, name: 'reason_choice' });
  const isOther = reasonChoice === SYNC_OTHER_SENTINEL;
  const busy = retryMutation.isPending;

  const onSubmit = async (values: RetrySyncFormValues) => {
    if (busy) return;
    const reason = resolveReasonValue(
      values.reason_choice,
      values.custom_reason
    );
    const sig = JSON.stringify([operationId, reason]);
    if (attemptRef.current?.signature !== sig) {
      attemptRef.current = { signature: sig, key: createIdempotencyKey() };
    }
    setError(null);
    try {
      const response = await retryMutation.mutateAsync({
        operationId,
        payload: { reason },
        idempotencyKey: attemptRef.current.key,
      });
      attemptRef.current = null;
      reset();
      onRetried(response);
    } catch (err: unknown) {
      const unmappedIssues: string[] = [];
      if (err instanceof ApiClientError && err.details?.length) {
        for (const detail of err.details) {
          const field = normalizeWireFieldPath(detail.field);
          if (field === 'reason') {
            setFieldError(isOther ? 'custom_reason' : 'reason_choice', {
              type: 'server',
              message: formatApiErrorText(detail.issue),
            });
          } else if (!isTechnicalProtocolField(field)) {
            const cleaned = formatApiErrorText(detail.issue, '').trim();
            if (cleaned) unmappedIssues.push(cleaned);
          }
        }
      }
      setError(
        formatSyncAdminMutationError(err, {
          action: 'retry',
          defaultTitle: 'Retry failed',
          fallbackMessage: 'Unable to retry the sync operation.',
          unmappedIssues,
        })
      );
    }
  };

  return (
    <form
      className="flex flex-col gap-3"
      onSubmit={(e) => void handleSubmit(onSubmit)(e)}
      noValidate
    >
      <p className="text-body-sm text-text-secondary">
        Reprocesses the saved offline operation using the latest Central Office
        catalog and stock state.
      </p>
      {error ? (
        <Alert
          variant="danger"
          title={error.title ?? 'Retry failed'}
          supportRef={error.supportRef}
        >
          {error.message}
        </Alert>
      ) : null}
      <Select
        label="Retry reason"
        options={RETRY_REASON_OPTIONS}
        disabled={busy}
        error={errors.reason_choice?.message}
        {...register('reason_choice', {
          onChange: (event: { target: { value: string } }) => {
            if (event.target.value !== SYNC_OTHER_SENTINEL) {
              setValue('custom_reason', '', { shouldValidate: true });
            }
          },
        })}
      />
      {isOther ? (
        <Textarea
          label="Custom retry reason"
          placeholder="Explain why this operation is ready to reprocess (3–500 characters)."
          rows={3}
          maxLength={SYNC_MAX_REASON_LENGTH}
          disabled={busy}
          error={errors.custom_reason?.message}
          {...register('custom_reason')}
        />
      ) : null}
      <div className="flex justify-end">
        <Button
          type="submit"
          isLoading={busy}
          disabled={busy}
          leadingIcon={<RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />}
        >
          Retry Operation
        </Button>
      </div>
    </form>
  );
}
