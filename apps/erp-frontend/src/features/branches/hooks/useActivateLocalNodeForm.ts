import { zodResolver } from '@hookform/resolvers/zod';
import { type BaseSyntheticEvent, useRef, useState } from 'react';
import { useForm } from 'react-hook-form';
import { toast } from '../../../lib/toast';
import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
} from '../../../types/api';
import {
  activateLocalNodeSchema,
  applyActivateLocalNodeServerErrors,
  toActivateLocalNodePayload,
  type ActivateLocalNodeFormValues,
  type ActivateLocalNodeServerError,
} from '../schemas/activateLocalNodeSchema';

export function useActivateLocalNodeForm({
  defaultCloudBaseUrl,
  isActivating,
  onActivate,
}: {
  defaultCloudBaseUrl: string;
  isActivating: boolean;
  onActivate: (
    payload: ActivateLocalNodeRequest
  ) => Promise<ActivateLocalNodeResult>;
}) {
  const [serverError, setServerError] =
    useState<ActivateLocalNodeServerError | null>(null);
  const [showAdvanced, setShowAdvanced] = useState(false);
  const { register, handleSubmit, setError, reset, formState } =
    useForm<ActivateLocalNodeFormValues>({
      resolver: zodResolver(activateLocalNodeSchema),
      mode: 'onTouched',
      defaultValues: { token: '', cloud_base_url: defaultCloudBaseUrl },
    });
  const submitting = useRef(false);
  const isBusy = formState.isSubmitting || isActivating;
  const advancedExpanded =
    showAdvanced || Boolean(formState.errors.cloud_base_url);

  const submitActivation = async (values: ActivateLocalNodeFormValues) => {
    if (isActivating || submitting.current) return;
    submitting.current = true;
    setServerError(null);
    try {
      const result = await onActivate(toActivateLocalNodePayload(values));
      reset({ token: '', cloud_base_url: result.cloud_base_url });
      if (result.bootstrap_applied) {
        toast.success(`Branch ${result.branch_code} activated and synced.`);
      } else {
        toast.warning('Branch activated. Snapshot not applied.');
      }
    } catch (error: unknown) {
      setServerError(applyActivateLocalNodeServerErrors(error, setError));
    } finally {
      submitting.current = false;
    }
  };

  return {
    serverError,
    isBusy,
    advancedExpanded,
    toggleAdvanced: () => setShowAdvanced((prev) => !prev),
    register,
    errors: formState.errors,
    onSubmit: (event?: BaseSyntheticEvent) =>
      handleSubmit(submitActivation)(event),
  };
}
