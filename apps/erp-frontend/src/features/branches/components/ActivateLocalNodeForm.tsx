import {
  ChevronDown,
  ChevronRight,
  Globe,
  KeyRound,
  RefreshCw,
} from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import type {
  ActivateLocalNodeRequest,
  ActivateLocalNodeResult,
} from '../../../types/api';
import { useActivateLocalNodeForm } from '../hooks/useActivateLocalNodeForm';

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
  const form = useActivateLocalNodeForm({
    defaultCloudBaseUrl,
    isActivating,
    onActivate,
  });
  const ChevronIcon = form.advancedExpanded ? ChevronDown : ChevronRight;

  return (
    <form
      onSubmit={(event) => void form.onSubmit(event)}
      className="flex flex-col gap-4"
      noValidate
    >
      <Alert variant="warning" title="One-Time Device Activation Code">
        Paste the one-time activation code generated in Central Office (valid
        for 15 minutes). Activating connects this terminal to its branch and
        downloads your catalog, staff, stock, and sales history.
      </Alert>
      {form.serverError ? (
        <Alert
          variant="danger"
          title={form.serverError.title}
          supportRef={form.serverError.supportRef}
        >
          <p>{form.serverError.message}</p>
          {form.serverError.isRetryable ? (
            <div className="mt-2">
              <Button
                type="button"
                variant="secondary"
                size="sm"
                disabled={form.isBusy}
                leadingIcon={
                  <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
                }
                onClick={() => void form.onSubmit()}
              >
                Retry
              </Button>
            </div>
          ) : null}
        </Alert>
      ) : null}
      {form.isBusy ? (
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
        disabled={form.isBusy}
        error={form.errors.token?.message}
        {...form.register('token')}
      />
      <div className="border-border bg-background/50 rounded-md border px-3.5 py-2.5">
        <button
          type="button"
          aria-expanded={form.advancedExpanded}
          onClick={form.toggleAdvanced}
          className="text-body-sm text-text-secondary hover:text-text focus-visible:ring-primary/30 inline-flex cursor-pointer items-center gap-1.5 rounded-sm font-medium transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none"
        >
          <ChevronIcon className="h-4 w-4" aria-hidden="true" />
          Advanced server address
        </button>
        {form.advancedExpanded ? (
          <div className="border-border mt-3 border-t pt-3">
            <Input
              label="Server address (optional)"
              type="url"
              placeholder="http://localhost:5001"
              autoComplete="off"
              leadingIcon={<Globe className="h-4 w-4" aria-hidden="true" />}
              disabled={form.isBusy}
              hint="Optional override. Leave blank to use the terminal's configured Central Office address."
              error={form.errors.cloud_base_url?.message}
              {...form.register('cloud_base_url')}
            />
          </div>
        ) : null}
      </div>
      <Button
        type="submit"
        variant="primary"
        fullWidth
        disabled={form.isBusy}
        isLoading={form.isBusy}
      >
        {form.isBusy ? 'Activating & syncing...' : 'Activate & Start Sync'}
      </Button>
    </form>
  );
}
