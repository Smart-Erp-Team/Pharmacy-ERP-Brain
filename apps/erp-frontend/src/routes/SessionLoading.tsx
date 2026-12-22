import { Loader } from 'lucide-react';
import { ForgeErpLogo } from '../components/ui/ForgeErpLogo';

export interface SessionLoadingProps {
  label?: string;
  overlay?: boolean;
}

export function SessionLoading({
  label = 'Loading session...',
  overlay = false,
}: SessionLoadingProps) {
  if (overlay) {
    return (
      <div
        data-testid="loading-spinner"
        className="bg-background/95 text-text fixed inset-0 z-[60] flex items-center justify-center backdrop-blur-sm transition-opacity duration-150 motion-reduce:transition-none"
      >
        <div className="flex flex-col items-center gap-3">
          <ForgeErpLogo size={32} />
          <div className="flex items-center gap-2">
            <Loader
              aria-hidden="true"
              className="text-primary h-4 w-4 animate-spin"
            />
            <span
              role="status"
              className="text-body text-text-secondary font-medium"
            >
              {label}
            </span>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div
      data-testid="loading-spinner"
      className="bg-background text-text flex min-h-screen items-center justify-center"
    >
      <div className="flex flex-col items-center gap-3">
        <ForgeErpLogo />
        <Loader
          aria-hidden="true"
          className="text-primary h-8 w-8 animate-spin"
        />
        <span
          role="status"
          className="text-body text-text-secondary font-medium"
        >
          {label}
        </span>
      </div>
    </div>
  );
}
