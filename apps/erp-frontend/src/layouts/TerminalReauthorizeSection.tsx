import { zodResolver } from '@hookform/resolvers/zod';
import { KeyRound, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { useReauthorizeLocalNodeMutation } from '../lib/api/useLocalNode';
import {
  applyReauthorizeLocalNodeServerErrors,
  reauthorizeLocalNodeSchema,
  toReauthorizeLocalNodePayload,
  type ReauthorizeLocalNodeFormValues,
  type ReauthorizeLocalNodeServerError,
} from '../lib/schemas/reauthorizeLocalNodeSchema';
import { toast } from '../lib/toast';
import type { LocalNodeStatus } from '../types/api';

export interface TerminalReauthorizeSectionProps {
  status: LocalNodeStatus;
  disabled?: boolean;
  onBusyChange?: (busy: boolean) => void;
}

export function TerminalReauthorizeSection({
  status,
  disabled = false,
  onBusyChange,
}: TerminalReauthorizeSectionProps) {
  const reauthorizeMutation = useReauthorizeLocalNodeMutation();
  const [serverError, setServerError] =
    useState<ReauthorizeLocalNodeServerError | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors },
  } = useForm<ReauthorizeLocalNodeFormValues>({
    resolver: zodResolver(reauthorizeLocalNodeSchema),
    mode: 'onTouched',
    defaultValues: { token: '' },
  });

  const tokenError = errors.token?.message;
  const busy = reauthorizeMutation.isPending;

  const onSubmit = async (values: ReauthorizeLocalNodeFormValues) => {
    if (busy || disabled) return;
    setServerError(null);
    onBusyChange?.(true);
    try {
      await reauthorizeMutation.mutateAsync(
        toReauthorizeLocalNodePayload(values, status.cloud_base_url)
      );
      reset();
      toast.success(
        'Terminal re-authorized. Local data was preserved and sync has resumed.'
      );
    } catch (error: unknown) {
      setServerError(applyReauthorizeLocalNodeServerErrors(error, setError));
    } finally {
      onBusyChange?.(false);
    }
  };

  return (
    <section
      aria-label="Re-authorize terminal"
      className={`flex flex-col gap-3 rounded-md border p-4 ${
        status.auth_failed
          ? 'border-warning bg-warning-soft/30'
          : 'border-border'
      }`}
    >
      <div className="flex items-center gap-2">
        <KeyRound
          className="text-primary h-4 w-4 shrink-0"
          aria-hidden="true"
        />
        <h3 className="text-text font-semibold">Re-authorize Terminal</h3>
      </div>

      {status.auth_failed ? (
        <Alert variant="warning" title="Sync authorization expired">
          Terminal sync authorization expired. Enter a new activation code for{' '}
          <strong className="text-text">
            {status.branch_code ?? 'this branch'}
          </strong>{' '}
          from Central Office to resume syncing.
        </Alert>
      ) : null}

      <p className="text-body-sm text-text-secondary">
        Refreshes this terminal&apos;s sync credential for the same branch.
        Unlike Reset, re-authorizing{' '}
        <strong className="text-text">
          keeps all local sales, stock, and queued updates intact
        </strong>
        .
      </p>

      <div className="border-border bg-background/60 text-caption flex items-center justify-between gap-2 rounded-sm border px-3 py-2">
        <span className="text-text-muted">Pinned Central Office server</span>
        <span className="text-text font-mono font-medium">
          {status.cloud_base_url ?? 'Configured on server'}
        </span>
      </div>

      {serverError ? (
        <Alert
          variant="danger"
          title={serverError.title}
          supportRef={serverError.supportRef}
        >
          {serverError.message}
        </Alert>
      ) : null}

      <form
        className="flex flex-col gap-3"
        onSubmit={(event) => void handleSubmit(onSubmit)(event)}
        noValidate
      >
        <Input
          label="New activation code"
          placeholder="Paste one-time code from Central Office"
          autoComplete="off"
          disabled={busy || disabled}
          error={tokenError}
          {...register('token')}
        />
        <div className="flex justify-end">
          <Button
            type="submit"
            variant={status.auth_failed ? 'primary' : 'secondary'}
            disabled={busy || disabled}
            isLoading={busy}
            leadingIcon={<ShieldCheck className="h-4 w-4" aria-hidden="true" />}
          >
            Re-authorize Terminal
          </Button>
        </div>
      </form>
    </section>
  );
}
