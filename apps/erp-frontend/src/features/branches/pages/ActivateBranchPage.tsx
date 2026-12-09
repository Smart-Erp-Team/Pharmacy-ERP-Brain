import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { toast } from 'react-toastify';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useAuth } from '../../../hooks/useAuth';
import {
  useActivateLocalNodeMutation,
  useLocalNodeStatusQuery,
  useResetLocalNodeMutation,
} from '../../../lib/api/useLocalNode';
import type { ActivateLocalNodeResult } from '../../../types/api';
import type { ApiNodeTarget } from '../../../types/ui';
import { ActivateLocalNodeCloudPrompt } from '../components/ActivateLocalNodeCloudPrompt';
import { ActivateLocalNodeDevResetBar } from '../components/ActivateLocalNodeDevResetBar';
import { ActivateLocalNodeEnrolledCard } from '../components/ActivateLocalNodeEnrolledCard';
import { ActivateLocalNodeForm } from '../components/ActivateLocalNodeForm';
import { ActivateLocalNodeStatusFallback } from '../components/ActivateLocalNodeStatusFallback';
import { ActivateLocalNodeSuccessCard } from '../components/ActivateLocalNodeSuccessCard';
import { ActivateLocalNodeSwitcher } from '../components/ActivateLocalNodeSwitcher';

export interface ActivateBranchPageProps {
  loginPath: string;
  homePath: string;
}

export function ActivateBranchPage({
  loginPath,
  homePath,
}: ActivateBranchPageProps) {
  const { activeNode, switchNode, isAuthenticated } = useAuth();
  const navigate = useNavigate();
  const isBranchLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({ enabled: isBranchLocal });
  const activateMutation = useActivateLocalNodeMutation();
  const resetMutation = useResetLocalNodeMutation();
  const [activationResult, setActivationResult] =
    useState<ActivateLocalNodeResult | null>(null);
  const [isSwitchingNode, setIsSwitchingNode] = useState(false);

  const status = statusQuery.data;
  const isEnrolled = status?.is_enrolled === true;
  const rawResetFlag: unknown = import.meta.env.VITE_ENABLE_LOCAL_NODE_RESET;
  const isResetFlagEnabled =
    typeof rawResetFlag === 'string' &&
    rawResetFlag.trim().toLowerCase() === 'true';
  const showDevReset =
    (import.meta.env.DEV || isResetFlagEnabled) &&
    isBranchLocal &&
    (activationResult !== null || isEnrolled);

  const handleSwitchNode = async (target: ApiNodeTarget) => {
    if (isSwitchingNode) return;
    setIsSwitchingNode(true);
    try {
      setActivationResult(null);
      await switchNode(target);
      if (target === 'cloud') navigate(loginPath);
    } finally {
      setIsSwitchingNode(false);
    }
  };

  const handleResetLocalNode = async () => {
    try {
      await resetMutation.mutateAsync();
      setActivationResult(null);
      toast.success('Local node reset. Ready for fresh activation.');
    } catch (error: unknown) {
      toast.error(
        error instanceof Error ? error.message : 'Unable to reset local node.'
      );
    }
  };

  return (
    <main className="bg-background flex min-h-screen items-center justify-center p-6">
      <div className="w-full max-w-lg">
        <PageHeading
          eyebrow="BranchLocal Setup"
          title="Activate Branch Terminal"
          description="Bind this BranchLocal node to your pharmacy branch and download its initial catalog and staff bootstrap."
          status={
            <Badge variant={isBranchLocal ? 'info' : 'neutral'} dot>
              {isBranchLocal ? 'BranchLocal' : 'Cloud Hub'}
            </Badge>
          }
        />

        <ActivateLocalNodeSwitcher
          activeNode={activeNode}
          disabled={isSwitchingNode}
          onSelect={(target) => void handleSwitchNode(target)}
        />

        <Card className="mt-4">
          <div className="flex flex-col gap-4 p-5">
            {!isBranchLocal ? (
              <ActivateLocalNodeCloudPrompt
                isSwitching={isSwitchingNode}
                onSwitchToBranchLocal={() =>
                  void handleSwitchNode('branchLocal')
                }
              />
            ) : statusQuery.isPending || statusQuery.isError ? (
              <ActivateLocalNodeStatusFallback
                isPending={statusQuery.isPending}
                errorMessage={statusQuery.error?.message}
                onRetry={() => void statusQuery.refetch()}
              />
            ) : activationResult ? (
              <ActivateLocalNodeSuccessCard
                result={activationResult}
                isAuthenticated={isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : isEnrolled && status ? (
              <ActivateLocalNodeEnrolledCard
                status={status}
                isAuthenticated={isAuthenticated}
                loginPath={loginPath}
                homePath={homePath}
              />
            ) : (
              <ActivateLocalNodeForm
                defaultCloudBaseUrl={status?.cloud_base_url ?? ''}
                isActivating={activateMutation.isPending}
                onActivate={activateMutation.mutateAsync}
                onActivated={setActivationResult}
              />
            )}

            {showDevReset ? (
              <ActivateLocalNodeDevResetBar
                isResetting={resetMutation.isPending}
                onReset={() => void handleResetLocalNode()}
              />
            ) : null}
          </div>
        </Card>
      </div>
    </main>
  );
}
