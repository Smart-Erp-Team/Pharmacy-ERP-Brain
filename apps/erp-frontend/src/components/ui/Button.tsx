import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { Loader } from 'lucide-react';

import { buttonVariants, type ButtonStyleOptions } from './buttonStyles';

export interface ButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement>, ButtonStyleOptions {
  isLoading?: boolean;

  leadingIcon?: ReactNode;
}

export function Button({
  variant,
  size,
  isLoading = false,
  fullWidth = false,
  leadingIcon,
  disabled,
  className = '',
  children,
  type = 'button',
  ...rest
}: ButtonProps) {
  const classes = buttonVariants({
    variant,
    size,
    fullWidth,
    className: isLoading ? `relative ${className}`.trim() : className,
  });

  return (
    <button
      type={type}
      className={classes}
      disabled={disabled || isLoading}
      aria-busy={isLoading || undefined}
      {...rest}
    >
      {isLoading ? (
        <>
          <span className="invisible inline-flex items-center gap-2">
            {leadingIcon}
            {children}
          </span>
          <span className="pointer-events-none absolute inset-0 flex items-center justify-center">
            <Loader className="h-4 w-4 animate-spin" aria-hidden="true" />
          </span>
        </>
      ) : (
        <>
          {leadingIcon}
          {children}
        </>
      )}
    </button>
  );
}
