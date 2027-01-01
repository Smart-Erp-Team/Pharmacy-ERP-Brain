import { CopyButton } from './CopyButton';
import { formatShortSupportRef } from '../../lib/api/errorFormatting';
import type { ReactNode } from 'react';
import {
  CircleAlert,
  CircleCheck,
  Info,
  Sparkles,
  TriangleAlert,
} from 'lucide-react';

export type AlertVariant = 'info' | 'success' | 'warning' | 'danger' | 'ai';

export type AlertProps = {
  title?: string;
  supportRef?: string;
  children?: ReactNode;
  variant?: AlertVariant;
  role?: 'alert' | 'status' | 'region' | 'none';
  className?: string;
};

const VARIANT_CLASSES: Record<AlertVariant, string> = {
  info: 'border-info/25 bg-info-soft text-info',
  success: 'border-success/25 bg-success-soft text-success',
  warning: 'border-warning/25 bg-warning-soft text-warning',
  danger: 'border-danger/25 bg-danger-soft text-danger',
  ai: 'border-ai/25 bg-ai-soft text-ai',
};

const VARIANT_ICONS: Record<AlertVariant, typeof Info> = {
  info: Info,
  success: CircleCheck,
  warning: TriangleAlert,
  danger: CircleAlert,
  ai: Sparkles,
};

/**
 * Inline notice (DESIGN.md §4 and §8): used for "Unavailable", "Awaiting
 * connected data" and local-preview notices. It never shows a fabricated value.
 */
export function Alert({
  title,
  supportRef,
  children,
  variant = 'info',
  role,
  className = '',
}: AlertProps) {
  const Icon = VARIANT_ICONS[variant];
  const resolvedRole = role ?? (variant === 'danger' ? 'alert' : 'status');

  return (
    <div
      role={resolvedRole}
      className={`flex min-w-0 items-start gap-2.5 rounded-md border px-3.5 py-3 [overflow-wrap:anywhere] ${VARIANT_CLASSES[variant]} ${className}`.trim()}
    >
      <Icon className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
      <div className="flex min-w-0 flex-col gap-0.5">
        {title ? <p className="text-body-sm font-semibold">{title}</p> : null}
        {children ? (
          <div className="text-body-sm text-text-secondary">{children}</div>
        ) : null}
        {supportRef?.trim() && (
          <div className="border-border text-caption text-text-secondary mt-1 flex flex-wrap items-center gap-1 border-t pt-1">
            <span>
              Support ref: <code>{formatShortSupportRef(supportRef)}</code>
            </span>
            <CopyButton
              value={supportRef}
              label="support reference"
              failureMessage="Clipboard access was blocked. Allow copying and try again."
            />
          </div>
        )}
      </div>
    </div>
  );
}
