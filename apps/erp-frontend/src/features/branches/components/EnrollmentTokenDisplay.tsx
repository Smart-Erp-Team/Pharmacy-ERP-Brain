import { useState } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { CopyButton } from '../../../components/ui/CopyButton';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import type { EnrollmentToken } from '../../../types/api';

export interface EnrollmentTokenDisplayProps {
  tokenData: EnrollmentToken;
  isExpired: boolean;
  remainingMs: number;
  onRetry: () => void;
}

function formatRemainingTime(remainingMs: number): string {
  if (!Number.isFinite(remainingMs) || remainingMs <= 0) {
    return 'Expired';
  }
  const totalSeconds = Math.floor(remainingMs / 1000);
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return `${minutes}m ${String(seconds).padStart(2, '0')}s remaining`;
}

export function EnrollmentTokenDisplay({
  tokenData,
  isExpired,
  remainingMs,
  onRetry,
}: EnrollmentTokenDisplayProps) {
  const [copyError, setCopyError] = useState<string | null>(null);

  return (
    <>
      <Alert variant="warning" title="One-Time Device Activation Code">
        Share this code securely with the Branch Terminal. It is valid for 15
        minutes, can be activated only once, and will not be shown again after
        closing this dialog.
      </Alert>

      <div className="border-border bg-background flex items-center justify-between gap-3 rounded-md border p-3">
        <code className="text-body text-text font-mono break-all select-all">
          {tokenData.token}
        </code>
        <CopyButton
          value={tokenData.token}
          label="Device activation code"
          withText
          disabled={isExpired}
          onError={setCopyError}
        />
      </div>

      {copyError ? <Alert variant="danger">{copyError}</Alert> : null}

      <div className="text-body-sm text-text-secondary flex flex-wrap items-center justify-between gap-2">
        <span>Expires: {formatUtcTimestamp(tokenData.expires_at)}</span>
        {isExpired ? (
          <Badge variant="danger">Expired</Badge>
        ) : (
          <span className="text-text font-mono font-medium">
            {formatRemainingTime(remainingMs)}
          </span>
        )}
      </div>

      {isExpired ? (
        <Alert variant="danger" title="Activation code expired">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <span>Generate a new code before activating the terminal.</span>
            <Button size="sm" variant="secondary" onClick={onRetry}>
              Generate new code
            </Button>
          </div>
        </Alert>
      ) : null}
    </>
  );
}
