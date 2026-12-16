import { ArrowRight, Building2 } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Modal } from '../../../components/ui/Modal';

export interface LandingOnboardingModalProps {
  readonly open: boolean;
  readonly onClose: () => void;
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

/**
 * Isolated onboarding modal seam so future SaaS self-service signup and
 * provisioning can replace this body without changing the rest of LandingPage.
 */
export function LandingOnboardingModal({
  open,
  onClose,
  loginPath,
  isActivatingTerminal,
  onActivateTerminal,
}: LandingOnboardingModalProps) {
  return (
    <Modal
      open={open}
      size="md"
      closeDisabled={isActivatingTerminal}
      onClose={onClose}
      eyebrow="Organization Onboarding"
      title="Get Started with ForgeERP"
      icon={<Building2 className="text-primary h-5 w-5" aria-hidden="true" />}
      footer={
        <Button
          variant="secondary"
          disabled={isActivatingTerminal}
          onClick={onClose}
        >
          Close
        </Button>
      }
    >
      <div className="flex flex-col gap-4">
        <Alert variant="info" title="Self-service onboarding is coming soon">
          Self-service SaaS subscription &amp; instant pharmacy provisioning is
          coming soon. New pharmacy organizations are currently provisioned by
          platform onboarding.
        </Alert>

        <p className="text-body text-text-secondary leading-relaxed">
          If your pharmacy organization has already been provisioned, choose how
          you would like to continue:
        </p>

        <div className="flex flex-col gap-2.5">
          <Link
            to={loginPath}
            aria-disabled={isActivatingTerminal || undefined}
            onClick={(event) => {
              if (isActivatingTerminal) {
                event.preventDefault();
                return;
              }
              onClose();
            }}
            data-autofocus
            className={buttonVariants({
              variant: 'primary',
              fullWidth: true,
              className: `h-auto min-h-10 justify-between px-4 py-2.5 text-left whitespace-normal ${isActivatingTerminal ? 'pointer-events-none opacity-60' : ''}`,
            })}
          >
            <span>Already have an Organization Code? Sign in</span>
            <ArrowRight className="h-4 w-4 shrink-0" aria-hidden="true" />
          </Link>

          <Button
            type="button"
            variant="secondary"
            fullWidth
            isLoading={isActivatingTerminal}
            disabled={isActivatingTerminal}
            onClick={onActivateTerminal}
            className="h-auto min-h-10 justify-between px-4 py-2.5 text-left whitespace-normal"
          >
            <span>Setting up an enrolled branch PC? Activate Terminal</span>
            <ArrowRight className="h-4 w-4 shrink-0" aria-hidden="true" />
          </Button>
        </div>
      </div>
    </Modal>
  );
}
