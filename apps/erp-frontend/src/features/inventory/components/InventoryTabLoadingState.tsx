import { Skeleton } from '../../../components/ui/Skeleton';

export interface InventoryTabLoadingStateProps {
  showSkeleton: boolean;
  label: string;
  className?: string;
}

export function InventoryTabLoadingState({
  showSkeleton,
  label,
  className = '',
}: InventoryTabLoadingStateProps) {
  if (!showSkeleton) {
    return <div aria-busy="true" className="min-h-40" />;
  }

  return (
    <div
      role="status"
      aria-busy="true"
      aria-label={label}
      className={`flex flex-col gap-2 ${className}`.trim()}
    >
      <Skeleton className="h-10 w-full" />
      <Skeleton className="h-10 w-full" />
    </div>
  );
}
