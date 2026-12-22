import { Link } from 'react-router-dom';

export interface LandingSignInLinkProps {
  readonly to: string;
  readonly disabled: boolean;
  readonly className: string;
  readonly children: React.ReactNode;
  readonly dataAutofocus?: boolean;
  readonly onNavigate?: () => void;
}

export function LandingSignInLink({
  to,
  disabled,
  className,
  children,
  dataAutofocus = false,
  onNavigate,
}: LandingSignInLinkProps) {
  return (
    <Link
      to={to}
      tabIndex={disabled ? -1 : undefined}
      aria-disabled={disabled || undefined}
      data-autofocus={dataAutofocus ? '' : undefined}
      onClick={(event) => {
        if (disabled) {
          event.preventDefault();
          return;
        }
        onNavigate?.();
      }}
      className={className}
    >
      {children}
    </Link>
  );
}
