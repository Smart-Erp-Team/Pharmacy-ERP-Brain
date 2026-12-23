import { useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { formatUtcTimestamp } from '../lib/dateUtils';
import { toast } from '../lib/toast';
import { Alert } from '../components/ui/Alert';
import { Modal } from '../components/ui/Modal';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import {
  useLocalNodeStatusQuery,
  useResetLocalNodeMutation,
} from '../lib/api/useLocalNode';
import type { LocalNodeStatus } from '../types/api';
import { resetSummary, resetFailure } from './terminalMessages';
import { PATHS } from '../routes/paths';

interface Props {
  status: LocalNodeStatus;
  onClose: () => void;
  onSync: () => void;
  syncing: boolean;
}

export function TerminalSettings({ status, onClose, onSync, syncing }: Props) {
  const navigate = useNavigate();
  const [code, setCode] = useState('');
  const lock = useRef(false);
  const check = useLocalNodeStatusQuery({ verifyOnMount: true });
  const reset = useResetLocalNodeMutation((res) => {
    toast.success(resetSummary(res));
    navigate(PATHS.ACTIVATE_BRANCH, { replace: true });
  });
  const error = reset.error;
  const { title, message, supportRef, issue, unavailable } =
    resetFailure(error);
  const busy = reset.isPending;
  const blocked =
    busy ||
    syncing ||
    unavailable ||
    check.isError ||
    check.isFetching ||
    !check.isFetchedAfterMount ||
    !status.branch_code?.trim() ||
    code !== status.branch_code;
  function submit() {
    if (blocked || lock.current) return;
    lock.current = true;
    reset.mutate(undefined, {
      onSettled: () => {
        lock.current = false;
      },
    });
  }
  return (
    <Modal
      size="lg"
      open
      title="Branch Terminal Settings"
      closeDisabled={busy}
      onClose={() => {
        if (!busy && !lock.current) onClose();
      }}
    >
      <div className="text-body flex flex-col gap-4 [overflow-wrap:anywhere]">
        <section className="border-border rounded-md border p-4">
          <h3 className="font-semibold">
            {status.branch_code} — {status.branch_name}
          </h3>
          <p>
            Connected to Central Office:{' '}
            {status.cloud_base_url ?? 'Unavailable'}
          </p>
          <p>Last full sync: {formatUtcTimestamp(status.last_bootstrap_at)}</p>
          <p>Pending updates: {status.pending_outbox_count}</p>
          <Button
            variant="secondary"
            disabled={busy}
            isLoading={syncing}
            onClick={onSync}
          >
            Sync Now
          </Button>
        </section>
        <section className="border-danger text-body flex flex-col gap-3 rounded-md border p-4">
          <h3 className="text-danger font-semibold">
            Disconnect &amp; Reset This Terminal
          </h3>
          <p>
            Pending updates will be synced to Central Office first. If Central
            Office cannot be reached or a sync conflict exists, reset will be
            blocked and no local data will be lost.
          </p>
          <p>
            Once synced, all local branch data on this terminal will be cleared
            and all users will be signed out. This includes local purchasing
            data.
          </p>
          {!status.branch_code?.trim() && (
            <Alert variant="warning">
              Branch code unavailable. Verify terminal status before unlinking.
            </Alert>
          )}
          <Input
            label={
              'Type branch code to confirm: ' +
              (status.branch_code ?? 'Unavailable')
            }
            autoComplete="off"
            disabled={busy || !status.branch_code?.trim()}
            value={code}
            onChange={(e) => setCode(e.target.value)}
          />
          {error && (
            <Alert variant="danger" title={title} supportRef={supportRef}>
              {[message, issue].filter(Boolean).join(' ')}
            </Alert>
          )}
          {(check.isError || !status.branch_code?.trim()) && (
            <Button
              disabled={busy || check.isFetching}
              onClick={() => void check.refetch()}
            >
              Retry status check
            </Button>
          )}
          {busy && (
            <p role="status">
              Syncing pending operations &amp; clearing local terminal data...
            </p>
          )}
          <Button
            variant="danger"
            disabled={blocked}
            isLoading={busy}
            onClick={submit}
          >
            {error ? 'Retry Sync & Reset' : 'Sync & Unlink Terminal'}
          </Button>
        </section>
      </div>
    </Modal>
  );
}
