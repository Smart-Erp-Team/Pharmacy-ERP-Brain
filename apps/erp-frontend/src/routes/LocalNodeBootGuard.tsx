import type { ReactNode } from 'react';
import { Button } from '../components/ui/Button';
import { Navigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { useLocalNodeStatusQuery } from '../lib/api/useLocalNode';
import { PATHS } from './paths';

export interface LocalNodeBootGuardProps {
  children: ReactNode;
}

/**
 * Guards routes when `activeNode === 'branchLocal'` by checking local-node
 * enrollment status and redirecting unenrolled devices to `/activate-branch`.
 * On `cloud`, renders children immediately with zero network requests.
 */
export function LocalNodeBootGuard({ children }: LocalNodeBootGuardProps) {
  const { activeNode, switchNode } = useAuth();
  const statusQuery = useLocalNodeStatusQuery({
    enabled: activeNode === 'branchLocal',
  });

  if (activeNode !== 'branchLocal') return <>{children}</>;
  if (statusQuery.isPending)
    return (
      <main role="status" className="grid min-h-screen place-items-center">
        Checking BranchLocal node status...
      </main>
    );
  if (statusQuery.isError && !statusQuery.data)
    return (
      <main className="flex min-h-screen flex-col items-center justify-center gap-4">
        <h1 role="alert">Cannot reach BranchLocal service</h1>
        <Button
          isLoading={statusQuery.isFetching}
          onClick={() => void statusQuery.refetch()}
        >
          Retry
        </Button>
        <Button variant="secondary" onClick={() => void switchNode('cloud')}>
          Switch to Cloud Hub
        </Button>
      </main>
    );
  if (statusQuery.data?.is_enrolled === false) {
    return <Navigate to={PATHS.ACTIVATE_BRANCH} replace />;
  }

  return <>{children}</>;
}
