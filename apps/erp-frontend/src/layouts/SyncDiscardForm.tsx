import { zodResolver } from '@hookform/resolvers/zod';
import { ArchiveX } from 'lucide-react';
import { useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { ApiClientError } from '../lib/api/client';
import {
  formatApiErrorText,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
  type ErrorFeedback,
} from '../lib/api/errorFormatting';
import { createIdempotencyKey } from '../lib/api/idempotency';
import { useDiscardSyncOperationMutation } from '../lib/api/useLocalNode';
import type { NormalizedSyncDiscardOperationResponse } from '../types/api';
import {
  SYNC_OTHER_SENTINEL,
  discardSyncFormSchema,
  formatSyncAdminMutationError,
  resolveReasonValue,
  type DiscardSyncFormValues,
} from './syncAdminSchemas';
import { SyncDiscardFields } from './SyncDiscardFields';

export interface SyncDiscardFormProps {
  operationId: string;
  onDiscarded: (outcome: NormalizedSyncDiscardOperationResponse) => void;
}

export function SyncDiscardForm({
  operationId,
  onDiscarded,
}: SyncDiscardFormProps) {
  const discardMutation = useDiscardSyncOperationMutation();
  const [error, setError] = useState<ErrorFeedback | null>(null);
  const attemptRef = useRef<{ signature: string; key: string } | null>(null);
  const {
    control,
    register,
    handleSubmit,
    setError: setFieldError,
    reset,
    formState: { errors },
  } = useForm<DiscardSyncFormValues>({
    resolver: zodResolver(discardSyncFormSchema),
    mode: 'onTouched',
    defaultValues: {
      reason_code_choice: '',
      custom_reason_code: '',
      reason_choice: '',
      custom_reason: '',
      requires_reconciliation: true,
    },
  });
  const [codeChoice, reasonChoice] = useWatch({
    control,
    name: ['reason_code_choice', 'reason_choice'],
  });
  const isCustomCode = codeChoice === SYNC_OTHER_SENTINEL;
  const isCustomReason = reasonChoice === SYNC_OTHER_SENTINEL;
  const busy = discardMutation.isPending;

  const onSubmit = async (values: DiscardSyncFormValues) => {
    if (busy) return;
    const reasonCode = resolveReasonValue(
      values.reason_code_choice,
      values.custom_reason_code
    );
    const reason = resolveReasonValue(
      values.reason_choice,
      values.custom_reason
    );
    const sig = JSON.stringify([
      operationId,
      reasonCode,
      reason,
      values.requires_reconciliation,
    ]);
    if (attemptRef.current?.signature !== sig) {
      attemptRef.current = { signature: sig, key: createIdempotencyKey() };
    }
    setError(null);
    try {
      const response = await discardMutation.mutateAsync({
        operationId,
        payload: {
          reason_code: reasonCode,
          reason,
          requires_reconciliation: values.requires_reconciliation,
        },
        idempotencyKey: attemptRef.current.key,
      });
      attemptRef.current = null;
      reset();
      onDiscarded(response);
    } catch (err: unknown) {
      const unmappedIssues: string[] = [];
      if (err instanceof ApiClientError && err.details?.length) {
        for (const d of err.details) {
          const field = normalizeWireFieldPath(d.field);
          if (field === 'reason_code')
            setFieldError(
              isCustomCode ? 'custom_reason_code' : 'reason_code_choice',
              { type: 'server', message: formatApiErrorText(d.issue) }
            );
          else if (field === 'reason')
            setFieldError(isCustomReason ? 'custom_reason' : 'reason_choice', {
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
          action: 'discard',
          defaultTitle: 'Discard failed',
          fallbackMessage: 'Unable to discard this sync operation.',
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
      <Alert variant="warning" title="Skip & flag for review">
        This update will be moved aside so remaining branch updates can sync.
        The audit trail is permanently preserved.
      </Alert>
      {error ? (
        <Alert
          variant="danger"
          title={error.title ?? 'Discard failed'}
          supportRef={error.supportRef}
        >
          {error.message}
        </Alert>
      ) : null}
      <SyncDiscardFields
        register={register}
        reasonCodeError={errors.reason_code_choice?.message}
        customReasonCodeError={errors.custom_reason_code?.message}
        reasonError={errors.reason_choice?.message}
        customReasonError={errors.custom_reason?.message}
        isCustomCode={isCustomCode}
        isCustomReason={isCustomReason}
        busy={busy}
      />
      <div className="flex justify-end">
        <Button
          type="submit"
          variant="danger"
          isLoading={busy}
          disabled={busy}
          leadingIcon={<ArchiveX className="h-3.5 w-3.5" aria-hidden="true" />}
        >
          Skip &amp; Flag for Review
        </Button>
      </div>
    </form>
  );
}
