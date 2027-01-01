import { Eye, EyeOff, X } from 'lucide-react';
import type { ReactNode } from 'react';

export interface InputTrailingControlsProps {
  suffix?: ReactNode;
  showClear: boolean;
  clearLabel: string;
  onClearClick: () => void;
  showPassword: boolean;
  passwordVisible: boolean;
  passwordDisabled?: boolean;
  onTogglePassword: () => void;
}

export function InputTrailingControls({
  suffix,
  showClear,
  clearLabel,
  onClearClick,
  showPassword,
  passwordVisible,
  passwordDisabled,
  onTogglePassword,
}: InputTrailingControlsProps) {
  const hasSuffix = suffix !== undefined && suffix !== null && suffix !== '';
  if (!hasSuffix && !showClear && !showPassword) return null;

  return (
    <div className="absolute top-1/2 right-1.5 flex -translate-y-1/2 items-center gap-1">
      {hasSuffix ? (
        <span className="text-caption text-text-muted pointer-events-none px-1.5 font-medium select-none">
          {suffix}
        </span>
      ) : null}
      {showClear ? (
        <button
          type="button"
          tabIndex={-1}
          aria-label={clearLabel}
          title={clearLabel}
          className="text-text-muted hover:text-text hover:bg-background focus-visible:ring-primary/40 cursor-pointer rounded-full p-1 focus-visible:ring-2 focus-visible:outline-none"
          onClick={onClearClick}
        >
          <X aria-hidden="true" className="h-3.5 w-3.5" />
        </button>
      ) : null}
      {showPassword ? (
        <button
          type="button"
          disabled={passwordDisabled}
          aria-label={passwordVisible ? 'Hide password' : 'Show password'}
          title={passwordVisible ? 'Hide password' : 'Show password'}
          className="text-text-secondary hover:text-text hover:bg-background focus-visible:ring-primary/40 cursor-pointer rounded-sm p-1.5 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed"
          onClick={onTogglePassword}
        >
          {passwordVisible ? (
            <EyeOff size={16} aria-hidden="true" />
          ) : (
            <Eye size={16} aria-hidden="true" />
          )}
        </button>
      ) : null}
    </div>
  );
}
