import { PauseCircle } from 'lucide-react';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Select } from '../components/ui/Select';
import { Textarea } from '../components/ui/Textarea';
import type { NormalizedSyncParkOperationResponse } from '../types/api';
import {
  PARK_REASON_OPTIONS,
  SYNC_MAX_REASON_LENGTH,
  SYNC_OTHER_SENTINEL,
} from './syncAdminSchemas';
import { useSyncParkForm } from './useSyncParkForm';

export interface SyncParkFormProps {
  operationId: string;
  isPayloadOpaque: boolean;
  onParked: (outcome: NormalizedSyncParkOperationResponse) => void;
}

export function SyncParkForm({
  operationId,
  isPayloadOpaque,
  onParked,
}: SyncParkFormProps) {
  const {
    register,
    setValue,
    errors,
    error,
    isOther,
    showOpaqueCheckbox,
    busy,
    submit,
  } = useSyncParkForm(operationId, isPayloadOpaque, onParked);

  return (
    <form className="flex flex-col gap-3" onSubmit={submit} noValidate>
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
          label="Custom park reason"
          placeholder="Explain why this update is being parked for later review (3–500 characters)."
          rows={3}
          maxLength={SYNC_MAX_REASON_LENGTH}
          disabled={busy}
          error={errors.custom_reason?.message}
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
              I understand this offline record&apos;s details cannot be read
              automatically, so dependent updates may wait until it is resolved.
            </span>
          </label>
          {errors.allow_opaque_park?.message ? (
            <p className="text-caption text-danger">
              {errors.allow_opaque_park.message}
            </p>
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
