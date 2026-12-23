import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import { Card, CardHeader } from '../components/ui/Card';
import { ForgeErpLogo } from '../components/ui/ForgeErpLogo';
import { useAuth } from '../hooks/useAuth';
import { useLocalNodeStatusQuery } from '../lib/api/useLocalNode';
import { PATHS } from './paths';
import { SessionLoading } from './SessionLoading';

export interface LocalNodeBootGuardProps {
  children: ReactNode;
}

/**
 * Guards routes when `activeNode === 'branchLocal'` by checking local-node
 * enrollment status and redirecting unenrolled devices to `/activate-branch`.
 * On `cloud`, renders children immediately with zero network requests.
 */
export function LocalNodeBootGuard({ children }: LocalNodeBootGuardProps) {
  const { activeNode, isAuthenticated, isSwitchingNode, switchNode } =
    useAuth();
  const statusQuery = useLocalNodeStatusQuery({
    enabled: activeNode === 'branchLocal' && !isSwitchingNode,
  });

  if (isSwitchingNode) return <>{children}</>;
  if (activeNode !== 'branchLocal') return <>{children}</>;
  if (statusQuery.isPending) {
    // Keep the authenticated workspace shell mounted during Cloud -> BranchLocal
    // switches so the persistent AppShell never tears down while status loads.
    if (isAuthenticated) {
      return <>{children}</>;
    }
    return <SessionLoading label="Connecting to branch terminal..." />;
  }
  if (statusQuery.isError && !statusQuery.data) {
    if (isAuthenticated) {
      return <>{children}</>;
    }
    return (
      <main className="bg-background text-text flex min-h-screen items-center justify-center p-6">
        <Card className="w-full max-w-md shadow-md">
          <div className="border-border flex items-center justify-center border-b px-5 py-4">
            <ForgeErpLogo size={32} subtitle="Branch Terminal" />
          </div>
          <CardHeader
            title="Branch terminal service offline"
            description="Verify the local branch service is running, or switch back to Central Office."
          />
          <div className="flex flex-col gap-4 p-5">
            <Alert variant="danger" title="Branch terminal unavailable">
              The branch terminal service did not respond. Retry once the
              service is online.
            </Alert>
            <div className="flex flex-wrap items-center justify-end gap-2">
              <Button
                variant="secondary"
                onClick={() => void switchNode('cloud')}
              >
                Switch to Central Office
              </Button>
              <Button
                variant="primary"
                isLoading={statusQuery.isFetching}
                onClick={() => void statusQuery.refetch()}
              >
                Retry
              </Button>
            </div>
          </div>
        </Card>
      </main>
    );
  }
  if (statusQuery.data?.is_enrolled === false) {
    return <Navigate to={PATHS.ACTIVATE_BRANCH} replace />;
  }

  return <>{children}</>;
}
