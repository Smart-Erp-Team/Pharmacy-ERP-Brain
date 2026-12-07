import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../../components/ui/Button';
import { useAuth } from '../../../hooks/useAuth';
import type { ApiNodeTarget } from '../../../types/ui';

export interface LoginNodeSwitcherProps {
  activateBranchPath?: string;
}

/**
 * Pre-login target node selector (`Cloud Hub` vs `BranchLocal`).
 * Shows a direct activation link when `BranchLocal` is active.
 */
export function LoginNodeSwitcher({
  activateBranchPath,
}: LoginNodeSwitcherProps) {
  const { activeNode, switchNode } = useAuth();
  const [isSwitching, setIsSwitching] = useState(false);

  const handleSelectNode = async (target: ApiNodeTarget) => {
    if (target === activeNode) {
      return;
    }
    setIsSwitching(true);
    try {
      await switchNode(target);
    } finally {
      setIsSwitching(false);
    }
  };

  return (
    <div className="mb-4 flex flex-col gap-2">
      <div
        role="group"
        aria-label="Target deployment node"
        className="border-border bg-background grid grid-cols-2 gap-1.5 rounded-md border p-1"
      >
        <Button
          type="button"
          variant={activeNode === 'cloud' ? 'primary' : 'ghost'}
          aria-pressed={activeNode === 'cloud'}
          disabled={isSwitching}
          onClick={() => void handleSelectNode('cloud')}
        >
          Cloud Hub
        </Button>
        <Button
          type="button"
          variant={activeNode === 'branchLocal' ? 'primary' : 'ghost'}
          aria-pressed={activeNode === 'branchLocal'}
          disabled={isSwitching}
          onClick={() => void handleSelectNode('branchLocal')}
        >
          BranchLocal
        </Button>
      </div>
      {activeNode === 'branchLocal' && activateBranchPath ? (
        <div className="text-right">
          <Link
            to={activateBranchPath}
            className="text-caption text-primary font-semibold hover:underline"
          >
            Activate branch device
          </Link>
        </div>
      ) : null}
    </div>
  );
}
