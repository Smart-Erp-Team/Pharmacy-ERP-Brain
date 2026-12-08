import { useRef } from 'react';
import { useMutation } from '@tanstack/react-query';
import {
  getStableAttemptKey,
  type AttemptKeyRecord,
} from '../../../lib/api/idempotency';
import type { ChangePasswordRequest } from '../../../types/api';
import { authService } from '../api/authService';

export interface ChangePasswordVariables {
  payload: ChangePasswordRequest;
  idempotencyKey?: string;
}

export function useChangePassword() {
  const attemptRef = useRef<AttemptKeyRecord | null>(null);

  return useMutation({
    mutationFn: ({ payload, idempotencyKey }: ChangePasswordVariables) =>
      authService.changePassword(payload, {
        idempotencyKey: getStableAttemptKey(
          attemptRef,
          JSON.stringify(payload),
          idempotencyKey
        ),
      }),
    onSuccess: () => {
      attemptRef.current = null;
    },
  });
}
