import { Eye, EyeOff } from 'lucide-react';
import { useState } from 'react';
import { formatUtcTimestamp } from '../../../lib/dateUtils';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { CopyButton } from '../../../components/ui/CopyButton';
import type { RedeemEnrollment } from '../../../types/api';

export interface BranchEnrollmentNavLink {
  readonly to: string;
  readonly label: string;
  readonly enrolledLabel?: string;
}

export interface BranchEnrollmentSuccessViewProps {
  readonly result: RedeemEnrollment;
  readonly navLink: BranchEnrollmentNavLink | null;
  readonly onReset: () => void;
}

function maskCredential(value: string): string {
  if (value.length <= 8) return '••••••••';
  return `${value.slice(0, 4)}${'•'.repeat(Math.min(20, value.length - 8))}${value.slice(-4)}`;
}

export function BranchEnrollmentSuccessView({
  result,
  navLink,
  onReset,
}: BranchEnrollmentSuccessViewProps) {
  const [showCredential, setShowCredential] = useState(false);

  return (
    <div className="flex flex-col gap-4">
      <Alert variant="success" title="Branch Terminal activated">
        This device is now connected to branch{' '}
        <span className="font-mono font-semibold">{result.branch_id}</span> and
        ready for its first full sync.
      </Alert>
      <dl className="border-border bg-background text-body-sm grid grid-cols-1 gap-2 rounded-md border p-3">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Organization</dt>
          <dd className="text-text font-mono break-all">
            {result.organization_id}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Branch</dt>
          <dd className="text-text font-mono break-all">{result.branch_id}</dd>
        </div>
        <div className="flex flex-col gap-1.5">
          <dt className="text-text-muted">Terminal access key</dt>
          <dd className="flex items-center justify-between gap-2">
            <span
              className={`text-text font-mono break-all ${
                showCredential ? 'select-all' : ''
              }`}
            >
              {showCredential
                ? result.runtime_credential
                : maskCredential(result.runtime_credential)}
            </span>
            <div className="flex shrink-0 items-center gap-1">
              <Button
                variant="ghost"
                size="icon"
                aria-label={
                  showCredential
                    ? 'Hide terminal access key'
                    : 'Show terminal access key'
                }
                aria-pressed={showCredential}
                onClick={() => setShowCredential((prev) => !prev)}
                leadingIcon={
                  showCredential ? (
                    <EyeOff className="h-4 w-4" aria-hidden="true" />
                  ) : (
                    <Eye className="h-4 w-4" aria-hidden="true" />
                  )
                }
              />
              <CopyButton
                value={result.runtime_credential}
                label="Terminal access key"
              />
            </div>
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Sync start point</dt>
          <dd className="text-text font-sans tabular-nums">
            {result.initial_sync_cursor}
          </dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-text-muted">Access key expiry</dt>
          <dd className="text-text">
            {formatUtcTimestamp(result.credential_expiry)}
          </dd>
        </div>
      </dl>
      <div className="flex flex-col gap-2">
        {navLink ? (
          <Link
            to={navLink.to}
            className={buttonVariants({
              variant: 'primary',
              fullWidth: true,
            })}
          >
            {navLink.enrolledLabel ?? navLink.label}
          </Link>
        ) : null}
        <Button variant="secondary" fullWidth onClick={onReset}>
          Activate another code
        </Button>
      </div>
    </div>
  );
}
