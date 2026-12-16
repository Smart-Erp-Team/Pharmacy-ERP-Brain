import { Loader } from 'lucide-react';
import { ForgeErpLogo } from '../components/ui/ForgeErpLogo';

export interface SessionLoadingProps {
  label?: string;
}

export function SessionLoading({
  label = 'Loading session...',
}: SessionLoadingProps) {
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
