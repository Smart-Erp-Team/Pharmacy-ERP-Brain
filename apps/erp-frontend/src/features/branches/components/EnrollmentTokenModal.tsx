import { useEffect, useState } from 'react';
import { KeyRound } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { Branch, EnrollmentToken } from '../../../types/api';
import { EnrollmentTokenDisplay } from './EnrollmentTokenDisplay';

export interface EnrollmentTokenModalProps {
  open: boolean;
  branch: Branch | null;
  tokenData: EnrollmentToken | null;
  isLoading: boolean;
  errorTitle?: string;
  errorMessage: string | null;
  isErrorRetryable?: boolean;
  supportRef?: string;
  onRetry: () => void;
  onClose: () => void;
}

function getRemainingMs(expiresAt: string, nowMs: number): number {
  return new Date(expiresAt).getTime() - nowMs;
}

export function EnrollmentTokenModal({
  open,
  branch,
  tokenData,
  isLoading,
  errorTitle,
  errorMessage,
  isErrorRetryable = true,
  supportRef,
  onRetry,
  onClose,
}: EnrollmentTokenModalProps) {
  const [nowMs, setNowMs] = useState(() => Date.now());
  const remainingMs = tokenData
    ? getRemainingMs(tokenData.expires_at, nowMs)
    : 0;
  const isExpired =
    Boolean(tokenData) && (!Number.isFinite(remainingMs) || remainingMs <= 0);

  useEffect(() => {
    if (!open || !tokenData || isExpired) return;
    const timer = window.setInterval(() => {
      const next = Date.now();
      setNowMs(next);
      if (getRemainingMs(tokenData.expires_at, next) <= 0) {
        window.clearInterval(timer);
      }
    }, 1000);
    return () => window.clearInterval(timer);
  }, [open, tokenData, isExpired]);

  const handleClose = () => {
    if (!isLoading) onClose();
  };

  return (
    <Modal
      open={open}
      closeDisabled={isLoading}
      onClose={handleClose}
      eyebrow={
        branch ? `${branch.branch_code} · ${branch.name}` : 'Branch device'
      }
      title="Device activation code"
      icon={<KeyRound className="h-4 w-4" aria-hidden="true" />}
      footer={
        isExpired ? (
          <>
            <Button
              variant="secondary"
              onClick={handleClose}
              disabled={isLoading}
            >
              Done
            </Button>
            <Button variant="primary" onClick={onRetry} isLoading={isLoading}>
              Generate new code
            </Button>
          </>
        ) : (
          <>
            {errorMessage && isErrorRetryable ? (
              <Button
                variant="secondary"
                onClick={onRetry}
                isLoading={isLoading}
              >
                Retry
              </Button>
            ) : null}
            <Button
              variant="primary"
              onClick={handleClose}
              disabled={isLoading}
            >
              Done
            </Button>
          </>
        )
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
            title={errorTitle ?? 'Could not generate activation code'}
          >
            {errorMessage}
          </Alert>
        ) : tokenData ? (
          <EnrollmentTokenDisplay
            key={tokenData.token}
            tokenData={tokenData}
            isExpired={isExpired}
            remainingMs={remainingMs}
          />
        ) : (
          <Alert variant="warning" title="No activation code available">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <span>No activation code is currently loaded.</span>
              <Button size="sm" variant="secondary" onClick={onRetry}>
                Generate new code
              </Button>
            </div>
          </Alert>
        )}
      </div>
    </Modal>
  );
}
