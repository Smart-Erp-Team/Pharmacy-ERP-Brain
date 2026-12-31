import { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { toast } from '../../../lib/toast';
import { LandingAiReadinessBanner } from '../components/LandingAiReadinessBanner';
import { LandingArchitectureSection } from '../components/LandingArchitectureSection';
import { LandingCapabilitiesSection } from '../components/LandingCapabilitiesSection';
import { LandingClosingCtaBand } from '../components/LandingClosingCtaBand';
import { LandingFooter } from '../components/LandingFooter';
import { LandingGettingStartedSection } from '../components/LandingGettingStartedSection';
import { LandingHeroSection } from '../components/LandingHeroSection';
import { LandingModuleShowcaseSection } from '../components/LandingModuleShowcaseSection';
import { LandingNavbar } from '../components/LandingNavbar';
import { LandingOnboardingModal } from '../components/LandingOnboardingModal';

export interface LandingPageProps {
  readonly loginPath: string;
  readonly activateBranchPath: string;
  readonly onActivationStateChange?: (isActivating: boolean) => void;
}

export function LandingPage({
  loginPath,
  activateBranchPath,
  onActivationStateChange,
}: LandingPageProps) {
  const { switchNode } = useAuth();
  const navigate = useNavigate();
  const [isOnboardingOpen, setIsOnboardingOpen] = useState(false);
  const [isActivatingTerminal, setIsActivatingTerminal] = useState(false);
  const isActivatingRef = useRef(false);
  const isMountedRef = useRef(true);
  const activationCallbackRef = useRef(onActivationStateChange);

  useEffect(() => {
    activationCallbackRef.current = onActivationStateChange;
  }, [onActivationStateChange]);

  useEffect(() => {
    isMountedRef.current = true;
    return () => {
      isMountedRef.current = false;
      activationCallbackRef.current?.(false);
    };
  }, []);

  const handleActivateTerminal = async () => {
    if (isActivatingRef.current) return;
    isActivatingRef.current = true;
    setIsActivatingTerminal(true);
    activationCallbackRef.current?.(true);

    try {
      await switchNode('branchLocal');
      if (!isMountedRef.current) return;
      navigate(activateBranchPath, {
        state: { allowEnrolledStatusView: true },
      });
    } catch (error: unknown) {
      if (!isMountedRef.current) return;
      isActivatingRef.current = false;
      setIsActivatingTerminal(false);
      activationCallbackRef.current?.(false);
      toast.error(
        formatApiErrorMessage(
          error,
          'Unable to switch to Branch Terminal. Please try again.'
        ),
        {
          id: 'landing-activate-switch-error',
          supportRef: getServerSupportTraceId(error),
        }
      );
    }
  };

  return (
    <div className="bg-background text-text flex min-h-screen flex-col">
      <LandingNavbar
        loginPath={loginPath}
        isActivatingTerminal={isActivatingTerminal}
        onActivateTerminal={() => void handleActivateTerminal()}
      />

      <main className="flex-1">
        <LandingHeroSection
          loginPath={loginPath}
          isActivatingTerminal={isActivatingTerminal}
          onOpenOnboarding={() => setIsOnboardingOpen(true)}
          onActivateTerminal={() => void handleActivateTerminal()}
        />
        <LandingModuleShowcaseSection />
        <LandingAiReadinessBanner />
        <LandingCapabilitiesSection />
        <LandingArchitectureSection />
        <LandingGettingStartedSection />
        <LandingClosingCtaBand
          loginPath={loginPath}
          isActivatingTerminal={isActivatingTerminal}
          onActivateTerminal={() => void handleActivateTerminal()}
        />
      </main>

      <LandingFooter
        loginPath={loginPath}
        isActivatingTerminal={isActivatingTerminal}
        onActivateTerminal={() => void handleActivateTerminal()}
      />

      <LandingOnboardingModal
        open={isOnboardingOpen}
        onClose={() => setIsOnboardingOpen(false)}
        loginPath={loginPath}
        isActivatingTerminal={isActivatingTerminal}
        onActivateTerminal={() => void handleActivateTerminal()}
      />
    </div>
  );
}

export default LandingPage;
