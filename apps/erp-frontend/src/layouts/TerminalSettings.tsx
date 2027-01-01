import { useState } from 'react';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Modal } from '../components/ui/Modal';
import { useLocalNodeStatusQuery } from '../lib/api/useLocalNode';
import { formatUtcTimestamp } from '../lib/dateUtils';
import type { LocalNodeStatus } from '../types/api';
import { TerminalReauthorizeSection } from './TerminalReauthorizeSection';
import { TerminalResetSection } from './TerminalResetSection';

interface Props {
  status: LocalNodeStatus;
  onClose: () => void;
  onSync: () => void;
  syncing: boolean;
}

export function TerminalSettings({ status, onClose, onSync, syncing }: Props) {
  const [isResetting, setIsResetting] = useState(false);
  const [isReauthorizing, setIsReauthorizing] = useState(false);
  const check = useLocalNodeStatusQuery({ verifyOnMount: true });
  const liveStatus = check.isError || !check.data ? status : check.data;
  const busy = isResetting || isReauthorizing;

  return (
    <Modal
      size="lg"
      open
      title="Branch Terminal Settings"
      closeDisabled={busy}
      onClose={() => {
        if (!busy) onClose();
      }}
      footer={
        <Button variant="secondary" disabled={busy} onClick={onClose}>
          Close
        </Button>
      }
    >
      <div className="text-body flex flex-col gap-4 [overflow-wrap:anywhere]">
        <section className="border-border flex flex-col gap-2 rounded-md border p-4">
          <h3 className="font-semibold">
            {liveStatus.branch_code} — {liveStatus.branch_name}
          </h3>
          <dl className="text-body-sm grid grid-cols-1 gap-1.5 sm:grid-cols-2">
            <div>
              <dt className="text-text-muted">Connected to Central Office</dt>
              <dd className="text-text font-medium">
                {liveStatus.cloud_base_url ?? 'Unavailable'}
              </dd>
            </div>
            <div>
              <dt className="text-text-muted">Last full sync</dt>
              <dd className="text-text tabular-nums">
                {formatUtcTimestamp(liveStatus.last_bootstrap_at)}
              </dd>
            </div>
            <div>
              <dt className="text-text-muted">Sync credential expires</dt>
              <dd className="text-text tabular-nums">
                {liveStatus.credential_expires_at
                  ? formatUtcTimestamp(liveStatus.credential_expires_at)
                  : 'Managed by server'}
              </dd>
            </div>
            <div>
              <dt className="text-text-muted">Pending updates</dt>
              <dd className="text-text font-semibold tabular-nums">
                {liveStatus.pending_outbox_count}
                {liveStatus.parked_outbox_count > 0
                  ? ` (${liveStatus.parked_outbox_count} parked awaiting Central Office review)`
                  : ''}
              </dd>
            </div>
          </dl>

          {liveStatus.last_sync_error_message ? (
            <Alert
              variant={liveStatus.auth_failed ? 'danger' : 'warning'}
              title={
                liveStatus.auth_failed
                  ? 'Authorization error'
                  : 'Last sync notice'
              }
            >
              {liveStatus.last_sync_error_message}
            </Alert>
          ) : null}

          <div className="pt-1">
            <Button
              variant="secondary"
              disabled={busy}
              isLoading={syncing}
              onClick={onSync}
            >
              Sync Now
            </Button>
          </div>
        </section>

        <TerminalReauthorizeSection
          status={liveStatus}
          disabled={isResetting || syncing}
          onBusyChange={setIsReauthorizing}
        />

        <TerminalResetSection
          status={liveStatus}
          syncing={syncing}
          reauthorizing={isReauthorizing}
          statusCheckError={check.isError}
          statusCheckFetching={check.isFetching}
          statusCheckVerified={check.isFetchedAfterMount}
          onRetryStatusCheck={() => void check.refetch()}
          onBusyChange={setIsResetting}
        />
      </div>
    </Modal>
  );
}
