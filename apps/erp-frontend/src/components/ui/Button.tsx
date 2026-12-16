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
  const classes = buttonVariants({ variant, size, fullWidth, className });

  return (
    <button
      type={type}
      className={classes}
      disabled={disabled || isLoading}
      aria-busy={isLoading || undefined}
      {...rest}
    >
      {isLoading ? (
        <Loader className="h-4 w-4 animate-spin" aria-hidden="true" />
      ) : (
        leadingIcon
      )}
      {children}
    </button>
  );
}
