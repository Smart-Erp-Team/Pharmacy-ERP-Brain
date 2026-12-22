import { useEffect, useState } from 'react';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { CopyButton } from '../../../components/ui/CopyButton';
import { KeyRound } from 'lucide-react';

import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { Branch, EnrollmentToken } from '../../../types/api';

export interface EnrollmentTokenModalProps {
  open: boolean;
  branch: Branch | null;
  tokenData: EnrollmentToken | null;
  isLoading: boolean;
  errorMessage: string | null;
  supportRef?: string;
  onRetry: () => void;
  onClose: () => void;
}

function formatRemainingTime(expiresAt: string, nowMs: number): string {
  const remainingMs = new Date(expiresAt).getTime() - nowMs;
  if (!Number.isFinite(remainingMs) || remainingMs <= 0) {
    return 'Expired';
  }
  const totalSeconds = Math.floor(remainingMs / 1000);
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return `${minutes}m ${String(seconds).padStart(2, '0')}s remaining`;
}

function TokenDisplay({ tokenData }: { tokenData: EnrollmentToken }) {
  const [copyError, setCopyError] = useState<string | null>(null);
  const [nowMs, setNowMs] = useState(() => Date.now());

  useEffect(() => {
    const timer = window.setInterval(() => {
      setNowMs(Date.now());
    }, 1000);

    return () => window.clearInterval(timer);
  }, [tokenData.token]);

  return (
    <>
      <Alert variant="warning" title="Single-use short-lived token">
        Share this token securely with the branch local terminal. It is valid
        for 15 minutes, can be redeemed only once, and will not be shown again
        after closing this dialog.
      </Alert>

      <div className="border-border bg-background flex items-center justify-between gap-3 rounded-md border p-3">
        <code className="text-body text-text font-mono break-all select-all">
          {tokenData.token}
        </code>
        <CopyButton
          value={tokenData.token}
          label="Enrollment token"
          withText
          onError={setCopyError}
        />
      </div>

      {copyError ? <Alert variant="danger">{copyError}</Alert> : null}

      <div className="text-body-sm text-text-secondary flex flex-wrap items-center justify-between gap-2">
        <span>Expires: {formatUtcTimestamp(tokenData.expires_at)}</span>
        <span className="text-text font-mono font-medium">
          {formatRemainingTime(tokenData.expires_at, nowMs)}
        </span>
      </div>
    </>
  );
}

export function EnrollmentTokenModal({
  open,
  branch,
  tokenData,
  isLoading,
  errorMessage,
  supportRef,
  onRetry,
  onClose,
}: EnrollmentTokenModalProps) {
  return (
    <Modal
      open={open}
      onClose={onClose}
      eyebrow={
        branch ? `${branch.branch_code} · ${branch.name}` : 'Branch device'
      }
      title="Branch enrollment token"
      icon={<KeyRound className="h-4 w-4" />}
      footer={
        <>
          {errorMessage ? (
            <Button variant="secondary" onClick={onRetry} isLoading={isLoading}>
              Retry
            </Button>
          ) : null}
          <Button variant="primary" onClick={onClose}>
            Done
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        {isLoading ? (
          <div className="flex flex-col gap-3" aria-busy="true">
            <Skeleton className="h-14 w-full" />
            <Skeleton className="h-16 w-full" />
          </div>
        ) : errorMessage ? (
          <Alert
            supportRef={supportRef}
            variant="danger"
            title="Could not generate enrollment token"
          >
            {errorMessage}
          </Alert>
        ) : tokenData ? (
          <TokenDisplay key={tokenData.token} tokenData={tokenData} />
        ) : null}
      </div>
    </Modal>
  );
}
