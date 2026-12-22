import { ArrowLeft, Cloud } from 'lucide-react';
import { useState } from 'react';
import { Link, Navigate } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useAuth } from '../../../hooks/useAuth';
import { useLocalNodeStatusQuery } from '../../../lib/api/useLocalNode';
import type { RedeemEnrollment } from '../../../types/api';
import { ActivateSetupSteps } from '../components/ActivateSetupSteps';
import { BranchEnrollmentForm } from '../components/BranchEnrollmentForm';
import {
  BranchEnrollmentSuccessView,
  type BranchEnrollmentNavLink,
} from '../components/BranchEnrollmentSuccessView';

export interface BranchEnrollmentPageProps {
  homePath?: string;
  loginPath?: string;
}

/** Enrollment is public on Cloud and guarded on BranchLocal terminals. */
export function BranchEnrollmentPage({
  homePath,
  loginPath,
}: BranchEnrollmentPageProps) {
  const { activeNode, isAuthenticated, runtime, switchNode } = useAuth();
  const isBranchLocalRuntime =
    activeNode === 'branchLocal' ||
    (isAuthenticated && runtime === 'BranchLocal');
  const statusQuery = useLocalNodeStatusQuery({
    enabled: isBranchLocalRuntime && !isAuthenticated,
  });
  const [isSwitchingToCloud, setIsSwitchingToCloud] = useState(false);
  const [enrolledResult, setEnrolledResult] = useState<RedeemEnrollment | null>(
    null
  );

  if (isBranchLocalRuntime && isAuthenticated) {
    return <Navigate to={homePath ?? loginPath ?? '/'} replace />;
  }

  if (
    isBranchLocalRuntime &&
    !isAuthenticated &&
    statusQuery.data?.is_enrolled === true
  ) {
    return <Navigate to={loginPath ?? homePath ?? '/'} replace />;
  }

  const handleSwitchToCloud = async () => {
    if (isSwitchingToCloud) {
      return;
    }
    setIsSwitchingToCloud(true);
    try {
      await switchNode('cloud');
    } finally {
      setIsSwitchingToCloud(false);
    }
  };

  const navLink: BranchEnrollmentNavLink | null = isAuthenticated
    ? homePath
      ? { to: homePath, label: 'Back to workspace' }
      : null
    : loginPath
      ? {
          to: loginPath,
          label: 'Go to sign in',
          enrolledLabel: 'Continue to sign in',
        }
      : null;

  return (
    <div className="bg-background flex min-h-screen items-center justify-center p-6">
      <div className="w-full max-w-md">
        <div className="mb-5 flex justify-center sm:justify-start">
          <ForgeErpLogo size={40} />
        </div>
        <PageHeading
          eyebrow="Device"
          title="Branch Enrollment"
          description="Activate this branch device with the enrollment token issued by the head office."
        />
        <ActivateSetupSteps currentStep={enrolledResult ? 3 : 2} />
        <Card className="mt-4">
          <div className="flex flex-col gap-4 p-5">
            {isBranchLocalRuntime ? (
              <div className="flex flex-col gap-3">
                <Alert variant="warning" title="Wrong deployment">
                  Device enrollment must target the Cloud ERP API. The current
                  connection targets a BranchLocal runtime, which does not
                  expose branch enrollment.
                </Alert>
                <Button
                  variant="secondary"
                  fullWidth
                  leadingIcon={<Cloud className="h-4 w-4" aria-hidden="true" />}
                  isLoading={isSwitchingToCloud}
                  disabled={isSwitchingToCloud}
                  onClick={() => void handleSwitchToCloud()}
                >
                  Switch to Cloud Hub
                </Button>
              </div>
            ) : null}

            {enrolledResult ? (
              <BranchEnrollmentSuccessView
                result={enrolledResult}
                navLink={navLink}
                onReset={() => setEnrolledResult(null)}
              />
            ) : (
              <>
                <Alert variant="warning" title="One-time use">
                  An enrollment token can be redeemed once. It expires shortly
                  after it is issued by the head office.
                </Alert>
                <BranchEnrollmentForm
                  disabled={isBranchLocalRuntime}
                  onEnrolled={setEnrolledResult}
                />
                {navLink ? (
                  <Link
                    to={navLink.to}
                    className="text-body-sm text-text-secondary hover:text-primary inline-flex items-center gap-1.5 font-medium transition-colors"
                  >
                    <ArrowLeft
                      className="h-3.5 w-3.5"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                    {navLink.label}
                  </Link>
                ) : null}
              </>
            )}
          </div>
        </Card>
      </div>
    </div>
  );
}
