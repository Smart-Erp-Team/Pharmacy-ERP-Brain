import { useState } from 'react';
import { Cloud, Store } from 'lucide-react';
import { useAuth } from '../../../hooks/useAuth';
import type { ApiNodeTarget } from '../../../types/ui';

/**
 * Pre-login segmented node selector (`Cloud Hub` vs `BranchLocal`).
 */
export function LoginNodeSwitcher() {
  const { activeNode, isSwitchingNode, switchNode } = useAuth();
  const [isSwitching, setIsSwitching] = useState(false);

  const disabled = isSwitching || isSwitchingNode;

  const handleSelectNode = async (target: ApiNodeTarget) => {
    if (disabled || target === activeNode) {
      return;
    }
    setIsSwitching(true);
    try {
      await switchNode(target);
    } finally {
      setIsSwitching(false);
    }
  };

  const baseClasses =
    'focus-visible:ring-primary/40 inline-flex min-h-[38px] cursor-pointer items-center justify-center gap-2 rounded-md px-3 text-body-sm font-semibold transition-all focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60';
  const activeClasses = 'bg-surface text-text shadow-sm ring-1 ring-border';
  const inactiveClasses = 'text-text-secondary hover:text-text';

  return (
    <div
      role="group"
      aria-label="Target deployment node"
      className="border-border bg-background mb-5 grid grid-cols-2 gap-1 rounded-lg border p-1"
    >
      <button
        type="button"
        aria-pressed={activeNode === 'cloud'}
        disabled={disabled}
        onClick={() => void handleSelectNode('cloud')}
        className={`${baseClasses} ${activeNode === 'cloud' ? activeClasses : inactiveClasses}`}
      >
        <Cloud className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        Cloud Hub
      </button>
      <button
        type="button"
        aria-pressed={activeNode === 'branchLocal'}
        disabled={disabled}
        onClick={() => void handleSelectNode('branchLocal')}
        className={`${baseClasses} ${activeNode === 'branchLocal' ? activeClasses : inactiveClasses}`}
      >
        <Store className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
        BranchLocal
      </button>
    </div>
  );
}
