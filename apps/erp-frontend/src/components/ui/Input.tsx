import { Eye, EyeOff, X } from 'lucide-react';
import {
  useCallback,
  useRef,
  useState,
  useId,
  type ComponentPropsWithRef,
  type ReactNode,
} from 'react';

export interface InputProps extends ComponentPropsWithRef<'input'> {
  label?: string;
  error?: string;
  hint?: string;
  leadingIcon?: ReactNode;
  clearable?: boolean;
  clearLabel?: string;
  onClear?: () => void;
  showPasswordToggle?: boolean;
}

export function Input({
  label,
  error,
  hint,
  leadingIcon,
  clearable,
  clearLabel = 'Clear search',
  onClear,
  showPasswordToggle = true,
  type,
  id,
  className = '',
  ref,
  ...rest
}: InputProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const setRef = useCallback(
    (node: HTMLInputElement | null) => {
      inputRef.current = node;
      if (typeof ref === 'function') return ref(node);
      if (ref) ref.current = node;
    },
    [ref]
  );
  const [visible, setVisible] = useState(false);
  const password = type === 'password' && showPasswordToggle;
  const clear =
    clearable &&
    type !== 'password' &&
    typeof rest.value === 'string' &&
    rest.value.length > 0 &&
    !rest.disabled &&
    !rest.readOnly;
  const generatedId = useId();
  const inputId = id ?? generatedId;
  const errorId = `${inputId}-error`;
  const hintId = `${inputId}-hint`;
  // Only the message that is actually rendered is referenced.
  const describedBy = error ? errorId : hint ? hintId : undefined;

  const inputClasses = [
    'h-9 w-full rounded-sm border bg-surface px-3 text-body text-text placeholder:text-text-muted',
    'transition-colors focus:border-primary focus:ring-2 focus:ring-primary/25 focus:outline-none',
    'disabled:cursor-not-allowed disabled:bg-background disabled:text-text-muted',
    leadingIcon ? 'pl-9' : '',
    error
      ? 'border-danger'
      : 'border-border-strong enabled:hover:border-text-muted/70',
    'shadow-[0_1px_2px_rgba(16,24,40,0.03)]',
    password ? 'pr-9' : clear ? 'pr-8' : '',
    clearable && type === 'search'
      ? '[&::-webkit-search-cancel-button]:appearance-none'
      : '',
    className,
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <div className="flex flex-col gap-1.5">
      {label ? (
        <label htmlFor={inputId} className="text-body text-text font-semibold">
          {label}
        </label>
      ) : null}
      <div className="relative">
        {leadingIcon ? (
          <span className="text-text-muted pointer-events-none absolute top-1/2 left-3 -translate-y-1/2">
            {leadingIcon}
          </span>
        ) : null}
        <input
          ref={setRef}
          type={password && visible ? 'text' : type}
          id={inputId}
          className={inputClasses}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
          {...rest}
        />
        {clear && (
          <button
            type="button"
            tabIndex={-1}
            aria-label={clearLabel}
            className="text-text-muted hover:text-text hover:bg-background focus-visible:ring-primary/40 absolute top-1/2 right-1.5 -translate-y-1/2 cursor-pointer rounded-full p-1 focus-visible:ring-2 focus-visible:outline-none"
            onClick={() => {
              onClear?.();
              inputRef.current?.focus();
            }}
          >
            <X aria-hidden="true" className="h-3.5 w-3.5" />
          </button>
        )}
        {password && (
          <button
            type="button"
            disabled={rest.disabled}
            aria-label={visible ? 'Hide password' : 'Show password'}
            className="text-text-secondary hover:text-text hover:bg-background focus-visible:ring-primary/40 absolute top-1/2 right-1 -translate-y-1/2 cursor-pointer rounded-sm p-1.5 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed"
            onClick={() => setVisible((v) => !v)}
          >
            {visible ? (
              <EyeOff size={16} aria-hidden="true" />
            ) : (
              <Eye size={16} aria-hidden="true" />
            )}
          </button>
        )}
      </div>
      {error ? (
        <p
          id={errorId}
          role="alert"
          className="text-body-sm text-danger font-medium"
        >
          {error}
        </p>
      ) : null}
      {hint && !error ? (
        <p id={hintId} className="text-body-sm text-text-muted">
          {hint}
        </p>
      ) : null}
    </div>
  );
}
