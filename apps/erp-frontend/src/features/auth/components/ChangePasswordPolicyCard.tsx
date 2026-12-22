import { CheckCircle2, RefreshCw, ShieldCheck } from 'lucide-react';
import { Card, CardHeader } from '../../../components/ui/Card';

const POLICY_ITEMS = [
  {
    icon: ShieldCheck,
    title: 'Strong password requirement',
    description:
      'Use a unique password that cannot be easily guessed or reused across pharmacy accounts.',
  },
  {
    icon: RefreshCw,
    title: 'Active session invalidation',
    description:
      'After updating your password, all existing tokens are revoked and you will be prompted to sign in again.',
  },
  {
    icon: CheckCircle2,
    title: 'Cloud-to-branch synchronization',
    description:
      'Credentials updated on Cloud Hub sync automatically to enrolled BranchLocal terminals on next sync.',
  },
] as const;

/**
 * Companion policy card shown beside the self-service Change Password form on desktop.
 */
export function ChangePasswordPolicyCard() {
  return (
    <Card>
      <CardHeader
        title="Password & Session Policy"
        description="What happens when you update your account password."
      />
      <ul className="flex flex-col gap-4 p-5">
        {POLICY_ITEMS.map(({ icon: Icon, title, description }) => (
          <li key={title} className="flex items-start gap-3">
            <span className="bg-primary-soft text-primary ring-primary/15 flex h-9 w-9 shrink-0 items-center justify-center rounded-xl ring-1 ring-inset">
              <Icon className="h-4 w-4" strokeWidth={1.75} aria-hidden="true" />
            </span>
            <div className="flex flex-col gap-0.5">
              <p className="text-body-sm text-text font-semibold">{title}</p>
              <p className="text-caption text-text-secondary leading-relaxed">
                {description}
              </p>
            </div>
          </li>
        ))}
      </ul>
    </Card>
  );
}
