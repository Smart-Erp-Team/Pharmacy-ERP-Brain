import { useQueryClient } from '@tanstack/react-query';
import type { UseFormSetError } from 'react-hook-form';
import { ApiClientError } from '../../../lib/api/client';
import { type ErrorFeedback } from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import { formatCurrencyAmount as formatMoney } from '../components/returns/returnDisplay';
import {
  formatSettleSuccessMessage,
  mapSettleRefundApiError,
  type SettleRefundFormValues,
  type SettleRefundTarget,
} from '../schemas/settleRefundSchema';
import { salesKeys } from './salesKeys';
import {
  pendingRefundNote,
  useSettleSalesReturnRefundMutation,
} from './useSalesReturns';

export function useSettleRefundSubmit() {
  const queryClient = useQueryClient();
  const settleMutation = useSettleSalesReturnRefundMutation();

  const submitSettlement = async (
    target: SettleRefundTarget,
    noteValue: string,
    setError: UseFormSetError<SettleRefundFormValues>,
    onSavedNote: (note: string | null) => void,
    onSuccess: () => void
  ): Promise<ErrorFeedback | null> => {
    try {
      const res = await settleMutation.mutateAsync({
        branchId: target.branchId,
        returnId: target.returnId,
        invoiceId: target.invoiceId,
        payload: { refund_method: 'CASH', note: noteValue.trim() || null },
      });
      toast.success(
        formatSettleSuccessMessage(res, target.currencyCode, formatMoney)
      );
      onSuccess();
      return null;
    } catch (error: unknown) {
      onSavedNote(pendingRefundNote(target));
      if (
        error instanceof ApiClientError &&
        error.code === 'INVALID_STATE_TRANSITION'
      ) {
        void Promise.all([
          queryClient.invalidateQueries({
            queryKey: salesKeys.returns.detail(target.returnId),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.returns.lists(),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.invoices.detail(target.invoiceId),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.invoices.lists(),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.invoices.summaries(),
          }),
        ]);
      }
      return mapSettleRefundApiError(error, setError);
    }
  };

  return { isPending: settleMutation.isPending, submitSettlement };
}
