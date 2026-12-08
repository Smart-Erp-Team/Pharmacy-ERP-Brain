import { Cloud, Server } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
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

  return (
    <div
      role="group"
      aria-label="Target API node"
      className="border-border bg-surface mt-4 grid grid-cols-2 gap-1 rounded-md border p-1 shadow-sm"
    >
      <Button
        variant={isCloud ? 'primary' : 'ghost'}
        disabled={disabled}
        aria-pressed={isCloud}
        leadingIcon={<Cloud className="h-4 w-4" />}
        onClick={() => onSelect('cloud')}
      >
        Cloud Hub
      </Button>
      <Button
        variant={isBranchLocal ? 'primary' : 'ghost'}
        disabled={disabled}
        aria-pressed={isBranchLocal}
        leadingIcon={<Server className="h-4 w-4" />}
        onClick={() => onSelect('branchLocal')}
      >
        BranchLocal
      </Button>
    </div>
  );
}
