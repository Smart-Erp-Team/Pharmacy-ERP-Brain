import { zodResolver } from '@hookform/resolvers/zod';
import { type FormEvent, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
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
  SYNC_OTHER_SENTINEL,
  formatSyncAdminMutationError,
  parkSyncFormSchema,
  resolveReasonValue,
  type ParkSyncFormValues,
} from './syncAdminSchemas';

function indicatesOpaqueParkRequired(error: unknown): boolean {
  if (!(error instanceof ApiClientError)) return false;
  if (error.details.some((d) => d.field === 'allow_opaque_park')) return true;
  return error.message.toLowerCase().includes('opaque');
}

export function useSyncParkForm(
  operationId: string,
  isPayloadOpaque: boolean,
  onParked: (outcome: NormalizedSyncParkOperationResponse) => void
) {
  const parkMutation = useParkSyncOperationMutation();
  const [error, setError] = useState<ErrorFeedback | null>(null);
  const [opaqueRequiredByServer, setOpaqueRequiredByServer] = useState(false);
  const attemptRef = useRef<{ signature: string; key: string } | null>(null);
  const form = useForm<ParkSyncFormValues>({
    resolver: zodResolver(parkSyncFormSchema),
    mode: 'onTouched',
    defaultValues: {
      reason_choice: '',
      custom_reason: '',
      allow_opaque_park: false,
    },
  });

  const reasonChoice = useWatch({
    control: form.control,
    name: 'reason_choice',
  });
  const isOther = reasonChoice === SYNC_OTHER_SENTINEL;
  const showOpaqueCheckbox = isPayloadOpaque || opaqueRequiredByServer;
  const busy = parkMutation.isPending;

  const onSubmit = async (values: ParkSyncFormValues) => {
    if (busy) return;
    if (showOpaqueCheckbox && !values.allow_opaque_park) {
      form.setError('allow_opaque_park', {
        type: 'manual',
        message: 'Confirm parking this unreadable offline record to continue.',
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
      form.reset();
      onParked(response);
    } catch (err: unknown) {
      const requiresOpaqueConfirm = indicatesOpaqueParkRequired(err);
      if (requiresOpaqueConfirm) setOpaqueRequiredByServer(true);
      const unmappedIssues: string[] = [];
      if (err instanceof ApiClientError && err.details?.length) {
        for (const detail of err.details) {
          const field = normalizeWireFieldPath(detail.field);
          if (field === 'reason') {
            form.setError(isOther ? 'custom_reason' : 'reason_choice', {
              type: 'server',
              message: formatApiErrorText(detail.issue),
            });
          } else if (field === 'allow_opaque_park') {
            form.setError('allow_opaque_park', {
              type: 'server',
              message:
                'Confirm parking this unreadable offline record to continue.',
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
            "This offline record's details cannot be read automatically. Check the confirmation box below to park it anyway.",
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

  const submit = (event: FormEvent<HTMLFormElement>) => {
    void form.handleSubmit(onSubmit)(event);
  };

  return {
    register: form.register,
    setValue: form.setValue,
    errors: form.formState.errors,
    error,
    isOther,
    showOpaqueCheckbox,
    busy,
    submit,
  };
}
