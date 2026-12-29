import { useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import {
  ChevronDown,
  ChevronRight,
  Globe,
  KeyRound,
  RefreshCw,
} from 'lucide-react';
import { useForm } from 'react-hook-form';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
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

export interface ActivateLocalNodeFormProps {
  defaultCloudBaseUrl?: string;
  isActivating: boolean;
  onActivate: (
    payload: ActivateLocalNodeRequest
  ) => Promise<ActivateLocalNodeResult>;
}

export function ActivateLocalNodeForm({
  defaultCloudBaseUrl = '',
  isActivating,
  onActivate,
}: ActivateLocalNodeFormProps) {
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

  return (
    <form
      onSubmit={(event) => void handleSubmit(submitActivation)(event)}
      className="flex flex-col gap-4"
      noValidate
    >
      <Alert variant="warning" title="One-Time Device Activation Code">
        Paste the one-time activation code generated in Central Office (valid
        for 15 minutes). Activating connects this terminal to its branch and
        downloads your catalog, staff, stock, and sales history.
      </Alert>
      {serverError ? (
        <Alert
          variant="danger"
          title={serverError.title}
          supportRef={serverError.supportRef}
        >
          <p>{serverError.message}</p>
          {serverError.isRetryable ? (
            <div className="mt-2">
              <Button
                type="button"
                variant="secondary"
                size="sm"
                disabled={isBusy}
                leadingIcon={
                  <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
                }
                onClick={() => void handleSubmit(submitActivation)()}
              >
                Retry
              </Button>
            </div>
          ) : null}
        </Alert>
      ) : null}
      {isBusy ? (
        <Alert variant="info" title="Activating Branch Terminal">
          Activating your code with Central Office and downloading stock and
          sales history...
        </Alert>
      ) : null}
      <Input
        label="Device activation code"
        placeholder="Paste one-time device activation code"
        autoComplete="off"
        required
        leadingIcon={<KeyRound className="h-4 w-4" aria-hidden="true" />}
        disabled={isBusy}
        error={formState.errors.token?.message}
        {...register('token')}
      />
      <div>
        <button
          type="button"
          aria-expanded={advancedExpanded}
          onClick={() => setShowAdvanced((prev) => !prev)}
          className="text-body-sm text-text-secondary hover:text-text focus-visible:ring-primary/40 inline-flex cursor-pointer items-center gap-1.5 rounded-sm font-medium focus-visible:ring-2 focus-visible:outline-none"
        >
          {advancedExpanded ? (
            <ChevronDown className="h-4 w-4" aria-hidden="true" />
          ) : (
            <ChevronRight className="h-4 w-4" aria-hidden="true" />
          )}
          Advanced server address
        </button>
        {advancedExpanded ? (
          <div className="mt-3">
            <Input
              label="Server address (optional)"
              type="url"
              placeholder="http://localhost:5001"
              autoComplete="off"
              leadingIcon={<Globe className="h-4 w-4" aria-hidden="true" />}
              disabled={isBusy}
              hint="Optional override. Leave blank to use the terminal's configured Central Office address."
              error={formState.errors.cloud_base_url?.message}
              {...register('cloud_base_url')}
            />
          </div>
        ) : null}
      </div>
      <Button
        type="submit"
        variant="primary"
        fullWidth
        disabled={isBusy}
        isLoading={isBusy}
      >
        {isBusy ? 'Activating & syncing...' : 'Activate & Start Sync'}
      </Button>
    </form>
  );
}
