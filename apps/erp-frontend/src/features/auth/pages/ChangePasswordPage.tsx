import { Cloud } from 'lucide-react';
import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { toast } from '../../../lib/toast';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useAuth } from '../../../hooks/useAuth';
import { ChangePasswordForm } from '../components/ChangePasswordForm';
import { ChangePasswordPolicyCard } from '../components/ChangePasswordPolicyCard';

export interface ChangePasswordPageProps {
  loginPath: string;
}

export function ChangePasswordPage({ loginPath }: ChangePasswordPageProps) {
  const {
    runtime,
    activeNode,
    isSwitchingNode: isAuthSwitchingNode,
    switchNode,
    resetSession,
    hasNodeSession,
    getIsAuthenticated,
  } = useAuth();
  const navigate = useNavigate();
  const [isSwitchingNode, setIsSwitchingNode] = useState(false);

  const isSwitchBusy = isSwitchingNode || isAuthSwitchingNode;
  const isBranchLocal =
    runtime === 'BranchLocal' || activeNode === 'branchLocal';

  const handlePasswordChanged = () => {
    resetSession();
    navigate(loginPath, { replace: true });
    toast.success(
      'Password changed successfully. Please sign in with your new password.'
    );
  };

  const handleSwitchToCloud = async () => {
    if (isSwitchBusy) {
      return;
    }
    setIsSwitchingNode(true);
    try {
      if (!hasNodeSession('cloud')) {
        navigate(loginPath, { replace: true });
      }
      await switchNode('cloud');
      if (!getIsAuthenticated() || !hasNodeSession('cloud')) {
        navigate(loginPath, { replace: true });
      }
    } finally {
      setIsSwitchingNode(false);
    }
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Account Security"
        title="Change Password"
        description="Update your account password. After changing your password, you will be signed out and prompted to sign in again."
      />

      <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-[minmax(0,1fr)_360px]">
        <Card>
          <CardHeader
            title="Self-service password update"
            description="Applies to your active account on Central Office and synchronizes to enrolled branches."
          />
          <div className="p-5">
            {isBranchLocal ? (
              <div className="flex flex-col gap-4">
                <Alert
                  variant="info"
                  title="Central Office connection required"
                >
                  Password changes must be performed while connected to Central
                  Office (and will sync automatically to this branch).
                </Alert>
                <div className="flex justify-start">
                  <Button
                    variant="primary"
                    leadingIcon={
                      <Cloud className="h-4 w-4" aria-hidden="true" />
                    }
                    isLoading={isSwitchBusy}
                    disabled={isSwitchBusy}
                    onClick={() => void handleSwitchToCloud()}
                  >
                    Switch to Central Office
                  </Button>
                </div>
              </div>
            ) : (
              <ChangePasswordForm onSuccess={handlePasswordChanged} />
            )}
          </div>
        </Card>

        <ChangePasswordPolicyCard />
      </div>
    </div>
  );
}
