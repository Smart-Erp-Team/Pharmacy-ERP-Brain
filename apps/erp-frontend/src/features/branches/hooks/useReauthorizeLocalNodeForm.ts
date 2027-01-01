import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useReauthorizeLocalNodeMutation } from '../../../lib/api/useLocalNode';
import {
  applyReauthorizeLocalNodeServerErrors,
  reauthorizeLocalNodeSchema,
  toReauthorizeLocalNodePayload,
  type ReauthorizeLocalNodeFormValues,
  type ReauthorizeLocalNodeServerError,
} from '../../../lib/schemas/reauthorizeLocalNodeSchema';
import { toast } from '../../../lib/toast';
import type { LocalNodeStatus } from '../../../types/api';

export function useReauthorizeLocalNodeForm({
  status,
  canReauthorize,
  onReauthorized,
}: {
  status: LocalNodeStatus;
  canReauthorize: boolean;
  onReauthorized?: () => void;
}) {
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

  const onSubmit = handleSubmit(async (values) => {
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
  });

  return {
    busy,
    serverError,
    reauthorizedAt,
    register,
    errors: formState.errors,
    onSubmit,
  };
}
