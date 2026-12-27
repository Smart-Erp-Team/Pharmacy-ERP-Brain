import { useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { useResetLocalNodeMutation } from '../lib/api/useLocalNode';
import { toast } from '../lib/toast';
import { PATHS } from '../routes/paths';
import type { LocalNodeStatus } from '../types/api';
import { resetFailure, resetSummary } from './terminalMessages';

export interface TerminalResetSectionProps {
  status: LocalNodeStatus;
  syncing: boolean;
  reauthorizing: boolean;
  statusCheckError: boolean;
  statusCheckFetching: boolean;
  statusCheckVerified: boolean;
  onRetryStatusCheck: () => void;
  onBusyChange?: (busy: boolean) => void;
}

export function TerminalResetSection({
  status,
  syncing,
  reauthorizing,
  statusCheckError,
  statusCheckFetching,
  statusCheckVerified,
  onRetryStatusCheck,
  onBusyChange,
}: TerminalResetSectionProps) {
  const navigate = useNavigate();
  const [code, setCode] = useState('');
  const lock = useRef(false);
  const reset = useResetLocalNodeMutation((res) => {
    toast.success(resetSummary(res));
    navigate(PATHS.ACTIVATE_BRANCH, { replace: true });
  });

  const error = reset.error;
  const { title, message, supportRef, issue, unavailable } =
    resetFailure(error);
  const busy = reset.isPending;

  const preflightBlock = status.auth_failed
    ? {
        title: 'Re-authorize before resetting',
        body: 'Terminal sync authorization has expired. Re-authorize this terminal above so pending updates can sync before resetting.',
      }
    : status.parked_outbox_count > 0
      ? {
          title: 'Reset blocked by parked updates',
          body: `${status.parked_outbox_count} parked update${status.parked_outbox_count === 1 ? '' : 's'} must be retried or discarded from Central Office (Audit & Settings → Sync Issues & Reviews) before this terminal can be reset.`,
        }
      : status.conflict_halted
        ? {
            title: 'Reset blocked by sync conflict',
            body: 'Sync is halted by a conflict. Resolve the blocked update in Central Office first so no local data is lost.',
          }
        : null;

  const hardPreflightBlock =
    status.auth_failed || status.parked_outbox_count > 0;

  const blocked =
    busy ||
    syncing ||
    reauthorizing ||
    unavailable ||
    hardPreflightBlock ||
    statusCheckError ||
    statusCheckFetching ||
    !statusCheckVerified ||
    !status.branch_code?.trim() ||
    code !== status.branch_code;

  function submit() {
    if (blocked || lock.current) return;
    lock.current = true;
    onBusyChange?.(true);
    reset.mutate(undefined, {
      onSettled: () => {
        lock.current = false;
        onBusyChange?.(false);
      },
    });
  }

  return (
    <section className="border-danger text-body flex flex-col gap-3 rounded-md border p-4">
      <h3 className="text-danger font-semibold">
        Disconnect &amp; Reset This Terminal
      </h3>
      <p>
        Pending updates will be synced to Central Office first. Once synced, all
        local branch data on this terminal will be cleared and all users will be
        signed out. This includes local purchasing data.
      </p>

      {preflightBlock ? (
        <Alert variant="warning" title={preflightBlock.title}>
          {preflightBlock.body}
        </Alert>
      ) : status.pending_outbox_count > 0 ? (
        <Alert variant="info" title="Pending updates will sync first">
          {status.pending_outbox_count} unsynced local update
          {status.pending_outbox_count === 1 ? '' : 's'} must finish uploading
          to Central Office before reset completes. If Central Office cannot be
          reached, reset will be blocked safely.
        </Alert>
      ) : null}

      {!status.branch_code?.trim() ? (
        <Alert variant="warning">
          Branch code unavailable. Verify terminal status before unlinking.
        </Alert>
      ) : null}

      <Input
        label={
          'Type branch code to confirm: ' +
          (status.branch_code ?? 'Unavailable')
        }
        autoComplete="off"
        disabled={
          busy ||
          reauthorizing ||
          hardPreflightBlock ||
          !status.branch_code?.trim()
        }
        value={code}
        onChange={(event) => setCode(event.target.value)}
      />

      {error ? (
        <Alert variant="danger" title={title} supportRef={supportRef}>
          {[message, issue].filter(Boolean).join(' ')}
        </Alert>
      ) : null}

      {statusCheckError || !status.branch_code?.trim() ? (
        <Button
          disabled={busy || statusCheckFetching}
          onClick={onRetryStatusCheck}
        >
          Retry status check
        </Button>
      ) : null}

      {busy ? (
        <p role="status">
          Syncing pending operations &amp; clearing local terminal data...
        </p>
      ) : null}

      <Button
        variant="danger"
        disabled={blocked}
        isLoading={busy}
        onClick={submit}
      >
        {error ? 'Retry Sync & Reset' : 'Sync & Unlink Terminal'}
      </Button>
    </section>
  );
}
