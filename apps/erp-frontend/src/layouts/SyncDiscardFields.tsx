import type { UseFormRegister } from 'react-hook-form';
import { Input } from '../components/ui/Input';
import { Select } from '../components/ui/Select';
import { Textarea } from '../components/ui/Textarea';
import {
  DISCARD_REASON_CODE_OPTIONS,
  DISCARD_REASON_DETAIL_OPTIONS,
  SYNC_MAX_REASON_CODE_LENGTH,
  SYNC_MAX_REASON_LENGTH,
  type DiscardSyncFormValues,
} from './syncAdminSchemas';

export interface SyncDiscardFieldsProps {
  register: UseFormRegister<DiscardSyncFormValues>;
  reasonCodeError?: string;
  customReasonCodeError?: string;
  reasonError?: string;
  customReasonError?: string;
  isCustomCode: boolean;
  isCustomReason: boolean;
  busy: boolean;
}

export function SyncDiscardFields({
  register,
  reasonCodeError,
  customReasonCodeError,
  reasonError,
  customReasonError,
  isCustomCode,
  isCustomReason,
  busy,
}: SyncDiscardFieldsProps) {
  return (
    <>
      <div className="grid gap-3 sm:grid-cols-2">
        <Select
          label="Reason code"
          options={DISCARD_REASON_CODE_OPTIONS}
          disabled={busy}
          error={reasonCodeError}
          {...register('reason_code_choice')}
        />
        <Select
          label="Reason details"
          options={DISCARD_REASON_DETAIL_OPTIONS}
          disabled={busy}
          error={reasonError}
          {...register('reason_choice')}
        />
      </div>
      {isCustomCode ? (
        <Input
          label="Custom reason code"
          placeholder="e.g. Duplicate sale"
          maxLength={SYNC_MAX_REASON_CODE_LENGTH}
          disabled={busy}
          error={customReasonCodeError}
          {...register('custom_reason_code')}
        />
      ) : null}
      {isCustomReason ? (
        <Textarea
          label="Custom reason explanation"
          placeholder="Explain why this update is being moved aside so remaining branch updates can sync (3–500 characters)."
          rows={3}
          maxLength={SYNC_MAX_REASON_LENGTH}
          disabled={busy}
          error={customReasonError}
          {...register('custom_reason')}
        />
      ) : null}
      <label className="border-border bg-background/60 flex cursor-pointer items-start gap-2.5 rounded-sm border p-3">
        <input
          type="checkbox"
          disabled={busy}
          className="border-border-strong accent-primary mt-0.5 h-4 w-4 shrink-0 rounded"
          {...register('requires_reconciliation')}
        />
        <span className="flex flex-col gap-0.5">
          <span className="text-body-sm text-text font-semibold">
            Queue for accounting &amp; inventory reconciliation
          </span>
          <span className="text-caption text-text-secondary">
            Adds a task in the Reconciliations tab so stock or cash differences
            can be verified and signed off.
          </span>
        </span>
      </label>
    </>
  );
}
