import { zodResolver } from '@hookform/resolvers/zod';
import { PauseCircle } from 'lucide-react';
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
import { useParkSyncOperationMutation } from '../lib/api/useLocalNode';
import type { NormalizedSyncParkOperationResponse } from '../types/api';
import {
  PARK_REASON_OPTIONS,
  SYNC_MAX_REASON_LENGTH,
  SYNC_OTHER_SENTINEL,
  formatSyncAdminMutationError,
  parkSyncFormSchema,
  resolveReasonValue,
  type ParkSyncFormValues,
} from './syncAdminSchemas';

export interface SyncParkFormProps {
  operationId: string;
  isPayloadOpaque: boolean;
  onParked: (outcome: NormalizedSyncParkOperationResponse) => void;
}

function indicatesOpaqueParkRequired(error: unknown): boolean {
  if (!(error instanceof ApiClientError)) return false;
  if (error.details.some((d) => d.field === 'allow_opaque_park')) return true;
  return error.message.toLowerCase().includes('opaque');
}

export function SyncParkForm({
  operationId,
  isPayloadOpaque,
  onParked,
}: SyncParkFormProps) {
  const parkMutation = useParkSyncOperationMutation();
  const [error, setError] = useState<ErrorFeedback | null>(null);
  const [opaqueRequiredByServer, setOpaqueRequiredByServer] = useState(false);
  const attemptRef = useRef<{ signature: string; key: string } | null>(null);
  const {
    control,
    register,
    handleSubmit,
    setValue,
    setError: setFieldError,
    reset,
    formState: { errors },
  } = useForm<ParkSyncFormValues>({
    resolver: zodResolver(parkSyncFormSchema),
    mode: 'onTouched',
    defaultValues: {
      reason_choice: '',
      custom_reason: '',
      allow_opaque_park: false,
    },
  });

  const reasonChoiceError = errors.reason_choice?.message;
  const customReasonError = errors.custom_reason?.message;
  const opaqueError = errors.allow_opaque_park?.message;
  const reasonChoice = useWatch({ control, name: 'reason_choice' });
  const isOther = reasonChoice === SYNC_OTHER_SENTINEL;
  const showOpaqueCheckbox = isPayloadOpaque || opaqueRequiredByServer;
  const busy = parkMutation.isPending;

  const onSubmit = async (values: ParkSyncFormValues) => {
    if (busy) return;
    if (showOpaqueCheckbox && !values.allow_opaque_park) {
      setFieldError('allow_opaque_park', {
        type: 'manual',
        message: 'Confirm parking this unreadable/opaque update to continue.',
      });
      return;
    }
    const reason = resolveReasonValue(
      values.reason_choice,
      values.custom_reason
    );
    const allowOpaque = showOpaqueCheckbox ? values.allow_opaque_park : false;
    const sig = JSON.stringify([operationId, reason, allowOpaque]);
    if (attemptRef.current?.signature !== sig) {
      attemptRef.current = { signature: sig, key: createIdempotencyKey() };
    }
    setError(null);
    try {
      const response = await parkMutation.mutateAsync({
        operationId,
        payload: { reason, allow_opaque_park: allowOpaque },
        idempotencyKey: attemptRef.current.key,
      });
      attemptRef.current = null;
      reset();
      onParked(response);
    } catch (err: unknown) {
      const requiresOpaqueConfirm = indicatesOpaqueParkRequired(err);
      if (requiresOpaqueConfirm) {
        setOpaqueRequiredByServer(true);
      }
      const unmappedIssues: string[] = [];
      if (err instanceof ApiClientError && err.details?.length) {
        for (const detail of err.details) {
          const field = normalizeWireFieldPath(detail.field);
          if (field === 'reason') {
            setFieldError(isOther ? 'custom_reason' : 'reason_choice', {
              type: 'server',
              message: formatApiErrorText(detail.issue),
            });
          } else if (field === 'allow_opaque_park') {
            setFieldError('allow_opaque_park', {
              type: 'server',
              message:
                'Confirm parking this unreadable/opaque update to continue.',
            });
          } else if (!isTechnicalProtocolField(field)) {
            const cleaned = formatApiErrorText(detail.issue, '').trim();
            if (cleaned) unmappedIssues.push(cleaned);
          }
        }
      }
      if (requiresOpaqueConfirm) {
        setError({
          title: 'Confirmation required to park',
          message:
            'This update’s payload cannot be inspected automatically. Check the confirmation box below to park it anyway.',
        });
      } else {
        setError(
          formatSyncAdminMutationError(err, {
            action: 'park',
            defaultTitle: 'Could not park update',
            fallbackMessage: 'Unable to park this sync operation.',
            unmappedIssues,
          })
        );
      }
    }
  };

  return (
    <form
      className="flex flex-col gap-3"
      onSubmit={(event) => void handleSubmit(onSubmit)(event)}
      noValidate
    >
      <p className="text-body-sm text-text-secondary">
        Moves this stuck update aside without discarding it so unrelated branch
        updates can continue syncing. You can retry or discard it later from the
        Parked (Bypassed) filter.
      </p>
      {error ? (
        <Alert
          variant="danger"
          title={error.title ?? 'Could not park update'}
          supportRef={error.supportRef}
        >
          {error.message}
        </Alert>
      ) : null}
      <Select
        label="Park reason"
        options={PARK_REASON_OPTIONS}
        disabled={busy}
        error={reasonChoiceError}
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
          label="Custom park reason"
          placeholder="Explain why this update is being parked for later review (3–500 characters)."
          rows={3}
          maxLength={SYNC_MAX_REASON_LENGTH}
          disabled={busy}
          error={customReasonError}
          {...register('custom_reason')}
        />
      ) : null}
      {showOpaqueCheckbox ? (
        <div className="border-warning bg-warning-soft/40 flex flex-col gap-1.5 rounded-md border p-3">
          <label className="text-body-sm text-text flex cursor-pointer items-start gap-2">
            <input
              type="checkbox"
              disabled={busy}
              className="mt-0.5 h-4 w-4 cursor-pointer"
              {...register('allow_opaque_park')}
            />
            <span>
              I understand this update&apos;s payload cannot be inspected
              automatically, so dependent updates may wait until it is resolved.
            </span>
          </label>
          {opaqueError ? (
            <p className="text-caption text-danger">{opaqueError}</p>
          ) : null}
        </div>
      ) : null}
      <div className="flex justify-end">
        <Button
          type="submit"
          variant="secondary"
          isLoading={busy}
          disabled={busy}
          leadingIcon={
            <PauseCircle className="h-3.5 w-3.5" aria-hidden="true" />
          }
        >
          Park Update
        </Button>
      </div>
    </form>
  );
}
