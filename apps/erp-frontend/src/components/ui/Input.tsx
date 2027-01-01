import {
  useCallback,
  useRef,
  useState,
  useId,
  type ComponentPropsWithRef,
  type ReactNode,
} from 'react';
import { InputTrailingControls } from './InputTrailingControls';

export interface InputProps extends ComponentPropsWithRef<'input'> {
  label?: string;
  error?: string;
  hint?: string;
  leadingIcon?: ReactNode;
  suffix?: ReactNode;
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
  suffix,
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
  const hasSuffix = suffix !== undefined && suffix !== null && suffix !== '';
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

  const trailingPadding =
    hasSuffix && (password || clear)
      ? 'pr-20'
      : hasSuffix
        ? 'pr-12'
        : password
          ? 'pr-9'
          : clear
            ? 'pr-8'
            : '';
  const inputClasses = [
    'h-9 w-full rounded-sm border bg-surface px-3 text-body-sm text-text placeholder:text-text-muted shadow-xs',
    'transition-colors duration-150 focus:border-primary focus:ring-2 focus:ring-primary/20 focus:outline-none',
    'disabled:cursor-not-allowed disabled:bg-background disabled:text-text-muted',
    leadingIcon ? 'pl-9' : '',
    error
      ? 'border-danger focus:border-danger focus:ring-danger/20'
      : 'border-border-strong enabled:hover:border-text-muted/70',
    trailingPadding,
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
        <div className="flex items-center gap-0.5">
          <label
            htmlFor={inputId}
            className="text-body-sm text-text font-medium"
          >
            {label}
          </label>
          {rest.required ? (
            <span
              aria-hidden="true"
              className="text-body-sm text-danger font-semibold"
            >
              *
            </span>
          ) : null}
        </div>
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
        <InputTrailingControls
          suffix={suffix}
          showClear={Boolean(clear)}
          clearLabel={clearLabel}
          onClearClick={() => {
            onClear?.();
            inputRef.current?.focus();
          }}
          showPassword={password}
          passwordVisible={visible}
          passwordDisabled={rest.disabled}
          onTogglePassword={() => setVisible((v) => !v)}
        />
      </div>
      {error ? (
        <p
          id={errorId}
          role="alert"
          className="text-body-sm text-danger font-medium"
        >
          {error}
        </p>
      ) : hint ? (
        <p id={hintId} className="text-body-sm text-text-muted">
          {hint}
        </p>
      ) : null}
    </div>
  );
}
