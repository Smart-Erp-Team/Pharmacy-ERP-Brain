import { useState } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { CopyButton } from '../../../components/ui/CopyButton';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import type { EnrollmentToken } from '../../../types/api';

export interface EnrollmentTokenDisplayProps {
  tokenData: EnrollmentToken;
  isExpired: boolean;
  remainingMs: number;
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
}: EnrollmentTokenDisplayProps) {
  const [copyError, setCopyError] = useState<string | null>(null);

  return (
    <>
      <Alert variant="warning" title="One-Time Device Activation Code">
        Share this code securely with the Branch Terminal. It is valid for 15
        minutes, can be activated only once, and will not be shown again after
        closing this dialog.
      </Alert>

      <div className="border-border-strong bg-background/70 flex items-center justify-between gap-3 rounded-md border px-3.5 py-3 shadow-xs">
        <code className="text-body text-text font-mono font-medium break-all select-all">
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

      <div className="border-border bg-surface text-body-sm text-text-secondary flex flex-wrap items-center justify-between gap-2 rounded-md border px-3.5 py-2.5">
        <span className="tabular-nums">
          Expires: {formatUtcTimestamp(tokenData.expires_at)}
        </span>
        {isExpired ? (
          <Badge variant="danger">Expired</Badge>
        ) : (
          <span className="text-text font-mono font-semibold tabular-nums">
            {formatRemainingTime(remainingMs)}
          </span>
        )}
      </div>

      {isExpired ? (
        <Alert variant="danger" title="Activation code expired">
          Generate a new code below before activating the terminal.
        </Alert>
      ) : null}
    </>
  );
}
