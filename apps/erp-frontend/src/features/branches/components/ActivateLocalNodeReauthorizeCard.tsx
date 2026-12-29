import { zodResolver } from '@hookform/resolvers/zod';
import { ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Input } from '../../../components/ui/Input';
import { useReauthorizeLocalNodeMutation } from '../../../lib/api/useLocalNode';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import {
  applyReauthorizeLocalNodeServerErrors,
  reauthorizeLocalNodeSchema,
  toReauthorizeLocalNodePayload,
  type ReauthorizeLocalNodeFormValues,
  type ReauthorizeLocalNodeServerError,
} from '../../../lib/schemas/reauthorizeLocalNodeSchema';
import { toast } from '../../../lib/toast';
import type { LocalNodeStatus } from '../../../types/api';
import { ActivateLocalNodeReauthorizeSummary } from './ActivateLocalNodeReauthorizeSummary';

export interface ActivateLocalNodeReauthorizeCardProps {
  status: LocalNodeStatus;
  isAuthenticated: boolean;
  canReauthorize: boolean;
  loginPath: string;
  homePath: string;
  onReauthorized?: () => void;
}

export function ActivateLocalNodeReauthorizeCard({
  status,
  isAuthenticated,
  canReauthorize,
  loginPath,
  homePath,
  onReauthorized,
}: ActivateLocalNodeReauthorizeCardProps) {
  const reauthorizeMutation = useReauthorizeLocalNodeMutation();
  const [serverError, setServerError] =
    useState<ReauthorizeLocalNodeServerError | null>(null);
  const [reauthorizedAt, setReauthorizedAt] = useState<string | null>(null);
  const { register, handleSubmit, setError, reset, formState } =
    useForm<ReauthorizeLocalNodeFormValues>({
      resolver: zodResolver(reauthorizeLocalNodeSchema),
      mode: 'onTouched',
      defaultValues: { token: '' },
    });

  const busy = reauthorizeMutation.isPending;
  const branchSummary = formatBranchLabel({
    branch_code: status.branch_code,
    name: status.branch_name,
  });

  const onSubmit = async (values: ReauthorizeLocalNodeFormValues) => {
    if (busy || !canReauthorize) return;
    setServerError(null);
    try {
      const result = await reauthorizeMutation.mutateAsync(
        toReauthorizeLocalNodePayload(values, status.cloud_base_url)
      );
      reset();
      setReauthorizedAt(result.credential_expires_at);
      onReauthorized?.();
      toast.success(
        'Terminal re-authorized. Local data was preserved and sync has resumed.'
      );
    } catch (error: unknown) {
      setServerError(applyReauthorizeLocalNodeServerErrors(error, setError));
    }
  };

  if (reauthorizedAt) {
    return (
      <div className="flex flex-col gap-4">
        <Alert variant="success" title="Terminal re-authorized">
          Sync authorization for{' '}
          <strong className="text-text">{branchSummary}</strong> has been
          restored. All local sales, stock, and queued updates were kept intact.
        </Alert>
        <p className="text-caption text-text-secondary tabular-nums">
          New credential expires: {formatUtcTimestamp(reauthorizedAt)}
        </p>
        <Link
          to={homePath}
          className={buttonVariants({ variant: 'primary', fullWidth: true })}
        >
          Back to workspace
        </Link>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <Alert variant="warning" title="Terminal sync authorization expired">
        This terminal is still connected to{' '}
        <strong className="text-text">{branchSummary}</strong>, but its sync
        credential expired. Re-authorizing keeps all local sales, stock, and
        queued updates intact.
      </Alert>
      <ActivateLocalNodeReauthorizeSummary
        branchSummary={branchSummary}
        status={status}
      />
      {canReauthorize ? (
        <form
          className="flex flex-col gap-3"
          onSubmit={(event) => void handleSubmit(onSubmit)(event)}
          noValidate
        >
          {serverError ? (
            <Alert
              variant="danger"
              title={serverError.title}
              supportRef={serverError.supportRef}
            >
              {serverError.message}
            </Alert>
          ) : null}
          <Input
            label="New activation code"
            placeholder="Paste one-time code from Central Office"
            autoComplete="off"
            required
            disabled={busy}
            error={formState.errors.token?.message}
            {...register('token')}
          />
          <Button
            type="submit"
            variant="primary"
            fullWidth
            isLoading={busy}
            disabled={busy}
            leadingIcon={<ShieldCheck className="h-4 w-4" aria-hidden="true" />}
          >
            Re-authorize Terminal
          </Button>
        </form>
      ) : (
        <div className="flex flex-col gap-3">
          <p className="text-body-sm text-text-secondary">
            {isAuthenticated
              ? 'Only an Admin with access to this branch can re-authorize this terminal.'
              : 'Sign in as an Admin on this terminal, then re-authorize using a new activation code from Central Office.'}
          </p>
          <Link
            to={isAuthenticated ? homePath : loginPath}
            className={buttonVariants({ variant: 'primary', fullWidth: true })}
          >
            {isAuthenticated ? 'Back to workspace' : 'Sign in as Admin'}
          </Link>
        </div>
      )}
    </div>
  );
}
