import { useState } from 'react';
import { Cloud, Store } from 'lucide-react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import { resolvePostNodeSwitchPath } from '../../../lib/routeCompatibility';
import type { ApiNodeTarget } from '../../../types/ui';

/**
 * Pre-login calm workspace mode pill (`Central Office` vs `Branch Terminal`)
 * with a discreet toggle link below the sign-in form.
 */
export function LoginNodeSwitcher() {
  const { activeNode, isSwitchingNode, switchNode, getIsAuthenticated } =
    useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const [isSwitching, setIsSwitching] = useState(false);

  const disabled = isSwitching || isSwitchingNode;
  const isLocal = activeNode === 'branchLocal';
  const nextNode: ApiNodeTarget = isLocal ? 'cloud' : 'branchLocal';

  const handleSwitch = async () => {
    if (disabled) {
      return;
    }
    setIsSwitching(true);
    try {
      await switchNode(nextNode);
      if (getIsAuthenticated()) {
        const nextPath = resolvePostNodeSwitchPath(
          location.pathname,
          location.search,
          nextNode
        );
        if (nextPath !== `${location.pathname}${location.search}`) {
          navigate(nextPath, { replace: true });
        }
      }
    } finally {
      setIsSwitching(false);
    }
  };

  return (
    <div
      role="group"
      aria-label="Target deployment node"
      className="mt-5 flex items-center justify-center gap-2 text-center"
    >
      <span className="border-border bg-background text-caption text-text-secondary inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 font-medium">
        {isLocal ? (
          <Store
            className="h-3.5 w-3.5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        ) : (
          <Cloud
            className="h-3.5 w-3.5"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        )}
        {isLocal ? 'Branch Terminal' : 'Central Office'}
      </span>
      <button
        type="button"
        disabled={disabled}
        onClick={() => void handleSwitch()}
        className="text-caption text-primary focus-visible:ring-primary/40 cursor-pointer rounded-sm font-semibold hover:underline focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60"
      >
        Switch mode
      </button>
    </div>
  );
}
