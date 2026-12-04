import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import type { UseFormSetError } from 'react-hook-form';
import { posSessionStorage } from '../../../lib/api/posSessionStorage';
import type {
  CreateSalesReturnRequest,
  NormalizedSalesInvoice,
} from '../../../types/api';
import { applySalesReturnFormApiError } from '../schemas/salesReturnErrorMapper';
import type { SalesReturnFormValues } from '../schemas/salesReturnSchema';
import {
  salesReturnAttemptScope,
  useCreateSalesReturnMutation,
} from './useSalesReturns';

export function useSalesReturnSubmission(
  invoice: NormalizedSalesInvoice,
  buildReturnDetailPath: (id: string) => string,
  setError: UseFormSetError<SalesReturnFormValues>
) {
  const navigate = useNavigate();
  const mutation = useCreateSalesReturnMutation();
  const scope = salesReturnAttemptScope(invoice.branch_id, invoice.invoice_id);
  const [pending, setPending] = useState(() =>
    posSessionStorage.getPendingAttempt(scope)
  );
  const [submitError, setSubmitError] = useState<string | null>(null);

  async function submit(
    payload: CreateSalesReturnRequest,
    retryPendingKey?: string
  ) {
    setSubmitError(null);
    try {
      const created = await mutation.mutateAsync({
        branchId: invoice.branch_id,
        payload,
        retryPendingKey,
      });
      navigate(buildReturnDetailPath(created.return_id));
    } catch (error) {
      setPending(posSessionStorage.getPendingAttempt(scope));
      setSubmitError(applySalesReturnFormApiError(error, setError));
    }
  }

  return { submit, pending, submitError, isPending: mutation.isPending };
}
