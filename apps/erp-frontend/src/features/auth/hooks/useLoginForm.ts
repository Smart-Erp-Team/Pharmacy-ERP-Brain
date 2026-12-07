import { zodResolver } from '@hookform/resolvers/zod';
import { isAxiosError } from 'axios';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { toast } from 'react-toastify';
import { ApiClientError } from '../../../lib/api/client';
import { useAuthStore } from '../../../stores/authStore';
import type { LoginRequest } from '../../../types/api';
import { loginSchema, type LoginFormValues } from '../schemas/loginSchema';

export const LOGIN_RETRY_COOLDOWN_MS = 2000;
export const LOGIN_ERROR_TOAST_ID = 'login-error';

const LOGIN_FIELDS: Record<keyof LoginFormValues, true> = {
  organization_code: true,
  username: true,
  password: true,
};

const isLoginField = (
  field: string | undefined
): field is keyof LoginFormValues =>
  typeof field === 'string' && Object.hasOwn(LOGIN_FIELDS, field);

const buildCredentialsSignature = (values: Partial<LoginFormValues>): string =>
  JSON.stringify([
    (values.organization_code ?? '').trim(),
    (values.username ?? '').trim(),
    values.password ?? '',
  ]);

const showDeduplicatedLoginError = (message: string): void => {
  if (toast.isActive(LOGIN_ERROR_TOAST_ID)) {
    toast.update(LOGIN_ERROR_TOAST_ID, {
      render: message,
      type: 'error',
    });
    return;
  }
  toast.error(message, { toastId: LOGIN_ERROR_TOAST_ID });
};

export interface UseLoginFormOptions {
  onSuccess: () => void;
  cooldownMs?: number;
}

export function useLoginForm({
  onSuccess,
  cooldownMs = LOGIN_RETRY_COOLDOWN_MS,
}: UseLoginFormOptions) {
  const login = useAuthStore((state) => state.login);
  const submittingRef = useRef(false);
  const cooldownTimerRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const [isLocked, setIsLocked] = useState(false);
  const [cooldownSeconds, setCooldownSeconds] = useState(0);
  const [rejectedSignature, setRejectedSignature] = useState<string | null>(
    null
  );

  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    mode: 'onTouched',
    defaultValues: { organization_code: '', username: '', password: '' },
  });

  const watchedValues = useWatch({ control });
  const currentSignature = buildCredentialsSignature(watchedValues);

  const clearCooldownTimer = () => {
    if (cooldownTimerRef.current !== null) {
      clearInterval(cooldownTimerRef.current);
      cooldownTimerRef.current = null;
    }
  };

  useEffect(() => clearCooldownTimer, []);

  const startCooldown = () => {
    clearCooldownTimer();
    if (cooldownMs <= 0) {
      setCooldownSeconds(0);
      return;
    }

    const expiresAt = Date.now() + cooldownMs;
    setCooldownSeconds(Math.ceil(cooldownMs / 1000));

    cooldownTimerRef.current = setInterval(() => {
      const remainingMs = expiresAt - Date.now();
      if (remainingMs <= 0) {
        clearCooldownTimer();
        setCooldownSeconds(0);
        return;
      }
      setCooldownSeconds(Math.ceil(remainingMs / 1000));
    }, 200);
  };

  const isBusy = isLocked || isSubmitting;
  const isCoolingDown = cooldownSeconds > 0;
  const isSameRejectedCredentials =
    rejectedSignature !== null && rejectedSignature === currentSignature;
  const isSubmitDisabled = isBusy || isCoolingDown || isSameRejectedCredentials;

  const onSubmit = async (values: LoginFormValues) => {
    const attemptSignature = buildCredentialsSignature(values);
    if (
      submittingRef.current ||
      cooldownSeconds > 0 ||
      rejectedSignature === attemptSignature
    ) {
      return;
    }

    submittingRef.current = true;
    setIsLocked(true);

    try {
      const payload: LoginRequest = {
        organization_code: values.organization_code,
        username: values.username,
        password: values.password,
      };
      await login(payload);
      clearCooldownTimer();
      setCooldownSeconds(0);
      setRejectedSignature(null);
      toast.dismiss(LOGIN_ERROR_TOAST_ID);
      toast.success('Signed in successfully');
      onSuccess();
    } catch (error: unknown) {
      submittingRef.current = false;
      setIsLocked(false);
      startCooldown();

      if (error instanceof ApiClientError) {
        let hasFieldError = false;

        for (const detail of error.details ?? []) {
          if (isLoginField(detail.field)) {
            setError(detail.field, { type: 'server', message: detail.issue });
            hasFieldError = true;
          }
        }

        if (hasFieldError) return;

        if (error.status === 401 || error.status === 403) {
          setRejectedSignature(attemptSignature);
          if (error.status === 401) {
            showDeduplicatedLoginError(
              'Invalid organization code or credentials.'
            );
            return;
          }
        }

        showDeduplicatedLoginError(
          error.trace_id
            ? `${error.message} (Ref: ${error.trace_id})`
            : error.message
        );
        return;
      }

      if (isAxiosError(error)) {
        showDeduplicatedLoginError(
          error.code === 'ECONNABORTED'
            ? 'The request timed out. Please try again.'
            : 'Cannot reach the server. Check your connection and try again.'
        );
        return;
      }

      showDeduplicatedLoginError('Unable to sign in. Please try again.');
    }
  };

  const handleFormSubmit = (event: FormEvent<HTMLFormElement>) => {
    if (submittingRef.current || isSubmitDisabled) {
      event.preventDefault();
      return;
    }
    void handleSubmit(onSubmit)(event);
  };

  const submitLabel = isBusy
    ? 'Signing in…'
    : isCoolingDown
      ? `Please wait (${cooldownSeconds}s)…`
      : 'Sign in';

  return {
    register,
    errors,
    isBusy,
    isSubmitDisabled,
    isSameRejectedCredentials,
    submitLabel,
    handleFormSubmit,
  };
}
