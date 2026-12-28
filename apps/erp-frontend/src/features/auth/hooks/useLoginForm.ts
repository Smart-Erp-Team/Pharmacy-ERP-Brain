import {
  formatApiErrorText,
  formatFriendlyApiErrorMessage,
  getServerSupportTraceId,
  isTechnicalProtocolField,
  normalizeWireFieldPath,
} from '../../../lib/api/errorFormatting';
import { zodResolver } from '@hookform/resolvers/zod';
import { isAxiosError, isCancel } from 'axios';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useForm, useWatch, type UseFormRegister } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import { tokenStorage } from '../../../lib/auth/tokenStorage';
import { ApiClientError } from '../../../lib/api/client';
import { useAuth } from '../../../hooks/useAuth';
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

const buildCredentialsSignature = (
  activeNode: string,
  values: Partial<LoginFormValues>
): string =>
  JSON.stringify([
    activeNode,
    (values.organization_code ?? '').trim(),
    (values.username ?? '').trim(),
    values.password ?? '',
  ]);

const buildAccountIdentity = (
  activeNode: string,
  values: Partial<LoginFormValues>
): string =>
  JSON.stringify([
    activeNode,
    (values.organization_code ?? '').trim(),
    (values.username ?? '').trim(),
  ]);

const parsePositiveIntegerSeconds = (raw: string): number | null => {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }
  const parsed = Number.parseInt(trimmed, 10);
  return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
};

export const extractLockoutSeconds = (error: ApiClientError): number | null => {
  if (
    typeof error.retryAfterSeconds === 'number' &&
    Number.isFinite(error.retryAfterSeconds) &&
    error.retryAfterSeconds > 0
  ) {
    return Math.ceil(error.retryAfterSeconds);
  }

  for (const detail of error.details) {
    if (detail.field === 'retry_after_seconds') {
      const parsed = parsePositiveIntegerSeconds(detail.issue);
      if (parsed !== null) {
        return parsed;
      }
    }
  }

  for (const detail of error.details) {
    if (detail.field === 'lockout_end') {
      const targetMs = Date.parse(detail.issue.trim());
      if (!Number.isNaN(targetMs)) {
        const deltaSeconds = Math.ceil((targetMs - Date.now()) / 1000);
        if (deltaSeconds > 0) {
          return deltaSeconds;
        }
      }
    }
  }

  return null;
};

export const formatLockoutCountdown = (totalSeconds: number): string => {
  const clamped = Math.max(0, Math.ceil(totalSeconds));
  const minutes = Math.floor(clamped / 60);
  const seconds = clamped % 60;
  return `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
};

const showDeduplicatedLoginError = (message: string, error?: unknown): void => {
  toast.error(message, {
    id: LOGIN_ERROR_TOAST_ID,
    supportRef: getServerSupportTraceId(error),
  });
};

export interface UseLoginFormOptions {
  onSuccess: () => void;
  cooldownMs?: number;
}

export function useLoginForm({
  onSuccess,
  cooldownMs = LOGIN_RETRY_COOLDOWN_MS,
}: UseLoginFormOptions) {
  const { activeNode, login, getInitError } = useAuth();
  const submittingRef = useRef(false);
  const cooldownTimerRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const lockoutTimerRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const lockedAccountKeyRef = useRef<string | null>(null);
  const [isLocked, setIsLocked] = useState(false);
  const [cooldownSeconds, setCooldownSeconds] = useState(0);
  const [lockoutRemainingSeconds, setLockoutRemainingSeconds] = useState(0);
  const [lockedAccountKey, setLockedAccountKey] = useState<string | null>(null);
  const [rejectedSignature, setRejectedSignature] = useState<string | null>(
    null
  );

  const initialOrgCode = tokenStorage.getLastOrganizationCode() ?? '';

  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    mode: 'onTouched',
    defaultValues: {
      organization_code: initialOrgCode,
      username: '',
      password: '',
    },
  });

  const watchedValues = useWatch({ control });
  const currentSignature = buildCredentialsSignature(activeNode, watchedValues);
  const currentAccountKey = buildAccountIdentity(activeNode, watchedValues);

  const clearCooldownTimer = () => {
    if (cooldownTimerRef.current !== null) {
      clearInterval(cooldownTimerRef.current);
      cooldownTimerRef.current = null;
    }
  };

  const clearLockoutTimer = () => {
    if (lockoutTimerRef.current !== null) {
      clearInterval(lockoutTimerRef.current);
      lockoutTimerRef.current = null;
    }
  };

  const clearLockoutState = () => {
    clearLockoutTimer();
    lockedAccountKeyRef.current = null;
    setLockedAccountKey(null);
    setLockoutRemainingSeconds(0);
  };

  const prevActiveNodeRef = useRef(activeNode);

  useEffect(() => {
    if (prevActiveNodeRef.current === activeNode) {
      return;
    }
    prevActiveNodeRef.current = activeNode;
    clearCooldownTimer();
    clearLockoutTimer();
    lockedAccountKeyRef.current = null;
    setCooldownSeconds(0);
    setLockedAccountKey(null);
    setLockoutRemainingSeconds(0);
    setRejectedSignature(null);
  }, [activeNode]);

  useEffect(
    () => () => {
      clearCooldownTimer();
      clearLockoutTimer();
    },
    []
  );

  const registerField: UseFormRegister<LoginFormValues> = (name, options) => {
    if (name === 'username' || name === 'organization_code') {
      const existingOnChange = options?.onChange;
      return register(name, {
        ...options,
        onChange: async (event) => {
          if (lockedAccountKeyRef.current !== null) {
            clearLockoutState();
          }
          if (existingOnChange) {
            await existingOnChange(event);
          }
        },
      });
    }
    return register(name, options);
  };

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

  const startLockout = (seconds: number, accountKey: string) => {
    clearCooldownTimer();
    clearLockoutTimer();
    setCooldownSeconds(0);
    setRejectedSignature(null);

    const initialSeconds = Math.max(1, Math.ceil(seconds));
    const expiresAt = Date.now() + initialSeconds * 1000;
    lockedAccountKeyRef.current = accountKey;
    setLockedAccountKey(accountKey);
    setLockoutRemainingSeconds(initialSeconds);

    lockoutTimerRef.current = setInterval(() => {
      const remainingMs = expiresAt - Date.now();
      if (remainingMs <= 0) {
        clearLockoutTimer();
        lockedAccountKeyRef.current = null;
        setLockedAccountKey(null);
        setLockoutRemainingSeconds(0);
        return;
      }
      setLockoutRemainingSeconds(Math.ceil(remainingMs / 1000));
    }, 1000);
  };

  const isBusy = isLocked || isSubmitting;
  const isCoolingDown = cooldownSeconds > 0;
  const isAccountLocked =
    lockoutRemainingSeconds > 0 &&
    lockedAccountKey !== null &&
    currentAccountKey === lockedAccountKey;
  const effectiveLockoutSeconds = isAccountLocked ? lockoutRemainingSeconds : 0;
  const formattedLockoutCountdown = formatLockoutCountdown(
    effectiveLockoutSeconds
  );
  const isSameRejectedCredentials =
    rejectedSignature !== null && rejectedSignature === currentSignature;
  const isSubmitDisabled =
    isBusy || isCoolingDown || isAccountLocked || isSameRejectedCredentials;

  const onSubmit = async (values: LoginFormValues) => {
    const attemptSignature = buildCredentialsSignature(activeNode, values);
    if (
      submittingRef.current ||
      cooldownSeconds > 0 ||
      isAccountLocked ||
      rejectedSignature === attemptSignature
    ) {
      return;
    }

    toast.dismiss('session-expired');
    submittingRef.current = true;
    setIsLocked(true);

    try {
      const payload: LoginRequest = {
        organization_code: values.organization_code,
        username: values.username,
        password: values.password,
      };
      await login(payload);
      tokenStorage.setLastOrganizationCode(values.organization_code);
      clearCooldownTimer();
      clearLockoutTimer();
      lockedAccountKeyRef.current = null;
      setLockedAccountKey(null);
      setLockoutRemainingSeconds(0);
      setCooldownSeconds(0);
      setRejectedSignature(null);
      toast.dismiss(LOGIN_ERROR_TOAST_ID);
      toast.success('Signed in successfully');
      onSuccess();
    } catch (error: unknown) {
      submittingRef.current = false;
      setIsLocked(false);

      // A failed /auth/me after a successful login is handled by SessionRecovery.
      if (isCancel(error) || getInitError()) {
        toast.dismiss(LOGIN_ERROR_TOAST_ID);
        return;
      }

      if (error instanceof ApiClientError && error.status === 403) {
        const lockoutSeconds = extractLockoutSeconds(error);
        if (lockoutSeconds !== null) {
          toast.dismiss(LOGIN_ERROR_TOAST_ID);
          startLockout(
            lockoutSeconds,
            buildAccountIdentity(activeNode, values)
          );
          return;
        }
      }

      startCooldown();

      if (error instanceof ApiClientError) {
        let hasFieldError = false;
        const unmappedIssues: string[] = [];

        for (const detail of error.details ?? []) {
          const normalizedField = normalizeWireFieldPath(detail.field);
          if (
            error.status !== undefined &&
            error.status >= 400 &&
            error.status < 500 &&
            isLoginField(normalizedField)
          ) {
            setError(normalizedField, {
              type: 'server',
              message: formatApiErrorText(detail.issue),
            });
            hasFieldError = true;
          } else if (
            error.status !== undefined &&
            error.status >= 400 &&
            error.status < 500 &&
            !isTechnicalProtocolField(normalizedField)
          ) {
            const cleaned = formatApiErrorText(detail.issue, '').trim();
            if (cleaned) {
              unmappedIssues.push(cleaned);
            }
          }
        }

        if (hasFieldError && unmappedIssues.length === 0) {
          toast.dismiss(LOGIN_ERROR_TOAST_ID);
          return;
        }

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
          formatFriendlyApiErrorMessage(
            error,
            'Unable to sign in. Please try again.',
            unmappedIssues
          ),
          error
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
    : isAccountLocked
      ? `Locked (${formattedLockoutCountdown})`
      : isCoolingDown
        ? `Please wait (${cooldownSeconds}s)…`
        : 'Sign in';

  return {
    register: registerField,
    hasPrefilledOrgCode: initialOrgCode.length > 0,
    errors,
    isBusy,
    isSubmitDisabled,
    isSameRejectedCredentials,
    isAccountLocked,
    lockoutRemainingSeconds: effectiveLockoutSeconds,
    formattedLockoutCountdown,
    submitLabel,
    handleFormSubmit,
  };
}
