import { ArrowRight, BookOpen, Building2 } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { Modal } from '../../../components/ui/Modal';
import { ONBOARDING_CHECKLIST } from '../data/landingContent';
import { LandingSignInLink } from './LandingSignInLink';

export interface LandingOnboardingModalProps {
  readonly open: boolean;
  readonly onClose: () => void;
  readonly loginPath: string;
  readonly isActivatingTerminal: boolean;
  readonly onActivateTerminal: () => void;
}

/**
 * Isolated onboarding modal seam presenting a Quick-Start Checklist until
 * self-service SaaS organization provisioning ships.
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
      eyebrow="Quick-Start Checklist"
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

        <ol className="border-border bg-background/60 flex flex-col gap-3 rounded-lg border p-4">
          {ONBOARDING_CHECKLIST.map((step) => (
            <li key={step.number} className="flex items-start gap-3">
              <span className="bg-primary-soft text-primary mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-xs font-bold">
                {step.number}
              </span>
              <div>
                <p className="text-text text-sm font-semibold">{step.title}</p>
                <p className="text-text-secondary mt-0.5 text-sm leading-relaxed">
                  {step.description}
                </p>
              </div>
            </li>
          ))}
        </ol>

        <div className="flex flex-col gap-2.5">
          <LandingSignInLink
            to={loginPath}
            disabled={isActivatingTerminal}
            dataAutofocus
            onNavigate={onClose}
            className={buttonVariants({
              variant: 'primary',
              fullWidth: true,
              className: `h-auto min-h-10 justify-between px-4 py-2.5 text-left whitespace-normal ${isActivatingTerminal ? 'pointer-events-none opacity-60' : ''}`,
            })}
          >
            <span>Already have an Organization Code? Sign in</span>
            <ArrowRight className="h-4 w-4 shrink-0" aria-hidden="true" />
          </LandingSignInLink>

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

          <a
            href="#getting-started"
            onClick={onClose}
            className="text-primary hover:text-primary-hover focus-visible:ring-primary/40 mt-0.5 inline-flex items-center justify-center gap-1.5 rounded-sm py-1.5 text-sm font-medium transition-colors hover:underline focus-visible:ring-2 focus-visible:outline-none"
          >
            <BookOpen className="h-4 w-4" aria-hidden="true" />
            <span>Jump to the step-by-step setup guide</span>
          </a>
        </div>
      </div>
    </Modal>
  );
}
