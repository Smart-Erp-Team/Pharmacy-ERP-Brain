import { Cloud, Server } from 'lucide-react';
import type { ApiNodeTarget } from '../../../types/ui';

export interface ActivateLocalNodeSwitcherProps {
  activeNode: ApiNodeTarget;
  disabled: boolean;
  onSelect: (target: ApiNodeTarget) => void;
}

export function ActivateLocalNodeSwitcher({
  activeNode,
  disabled,
  onSelect,
}: ActivateLocalNodeSwitcherProps) {
  const isCloud = activeNode === 'cloud';
  const isBranchLocal = activeNode === 'branchLocal';
  const baseClasses =
    'focus-visible:ring-primary/30 inline-flex h-9 cursor-pointer items-center justify-center gap-2 rounded-sm px-3 text-body-sm font-semibold transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-55';
  const activeClasses = 'bg-surface text-text shadow-xs ring-1 ring-border';
  const inactiveClasses = 'text-text-secondary hover:text-text';

  return (
    <div
      role="group"
      aria-label="Connection mode"
      className="border-border bg-background mt-4 grid grid-cols-2 gap-1 rounded-md border p-1"
    >
      <button
        type="button"
        disabled={disabled}
        aria-pressed={isCloud}
        onClick={() => onSelect('cloud')}
        className={`${baseClasses} ${isCloud ? activeClasses : inactiveClasses}`}
      >
        <Cloud className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        Central Office
      </button>
      <button
        type="button"
        disabled={disabled}
        aria-pressed={isBranchLocal}
        onClick={() => onSelect('branchLocal')}
        className={`${baseClasses} ${isBranchLocal ? activeClasses : inactiveClasses}`}
      >
        <Server className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        Branch Terminal
      </button>
    </div>
  );
}
