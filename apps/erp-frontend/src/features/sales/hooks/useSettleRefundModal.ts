import { useEffect, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  SETTLE_REFUND_DEFAULT_VALUES,
  settleRefundSchema,
  type SettleRefundFormValues,
  type SettleRefundTarget,
} from '../schemas/settleRefundSchema';
import { pendingRefundNote } from './useSalesReturns';
import { useSettleRefundSubmit } from './useSettleRefundForm';

export function useSettleRefundModal(
  target: SettleRefundTarget | null,
  onClose: () => void
) {
  const [serverError, setServerError] = useState<ErrorFeedback | null>(null);
  const { isPending, submitSettlement } = useSettleRefundSubmit();
  const targetBranchId = target?.branchId ?? '';
  const targetReturnId = target?.returnId ?? '';
  const [savedNote, setSavedNote] = useState(() => pendingRefundNote(target));
  const form = useForm<SettleRefundFormValues>({
    resolver: zodResolver(settleRefundSchema),
    defaultValues: { note: savedNote ?? '' },
    mode: 'onTouched',
  });
  const { reset, setFocus } = form;

  useEffect(() => {
    const nextSaved =
      targetBranchId && targetReturnId
        ? pendingRefundNote({
            branchId: targetBranchId,
            returnId: targetReturnId,
          })
        : null;
    reset({ note: nextSaved ?? '' });
  }, [targetBranchId, targetReturnId, reset]);

  const note = useWatch({ control: form.control, name: 'note' });
  const isBusy = form.formState.isSubmitting || isPending;

  useEffect(() => {
    if (!isBusy && serverError) setFocus('note');
  }, [isBusy, serverError, setFocus]);

  const handleClose = () => {
    if (isBusy) return;
    form.reset(SETTLE_REFUND_DEFAULT_VALUES);
    setServerError(null);
    onClose();
  };

  const onSubmit = form.handleSubmit(async ({ note: noteValue }) => {
    if (!target || isBusy) return;
    setServerError(null);
    const error = await submitSettlement(
      target,
      noteValue,
      form.setError,
      setSavedNote,
      onClose
    );
    if (error) setServerError(error);
  });

  return { form, note, isBusy, savedNote, serverError, handleClose, onSubmit };
}
