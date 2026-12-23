import { toast as sonner } from 'sonner';
import { formatShortSupportRef } from './api/errorFormatting';

interface ToastAction {
  readonly label: string;
  readonly onClick: () => void;
}

interface ToastOptions {
  id?: string;
  description?: string;
  supportRef?: string;
  action?: ToastAction;
}
const durations = { success: 3500, info: 4000, warning: 5000, error: 6000 };

async function copyReference(ref: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(ref);
    toast.dismiss('support-ref-copy-error');
    toast.success('Support reference copied');
  } catch {
    toast.error('Clipboard access was blocked. Allow copying and try again.', {
      id: 'support-ref-copy-error',
    });
  }
}

function notify(level: keyof typeof durations) {
  return (
    message: string,
    { id, description, supportRef, action }: ToastOptions = {}
  ): string | number => {
    const ref = supportRef?.trim() ? supportRef : undefined;
    const resolvedAction = ref
      ? {
          label: 'Copy ref',
          onClick: (event: React.MouseEvent<HTMLButtonElement>) => {
            event.preventDefault();
            void copyReference(ref);
          },
        }
      : action
        ? {
            label: action.label,
            onClick: () => {
              action.onClick();
            },
          }
        : undefined;
    return sonner[level](message, {
      id,
      duration: durations[level],
      description: ref
        ? [description, 'Support ref: ' + formatShortSupportRef(ref)]
            .filter(Boolean)
            .join(' · ')
        : description,
      action: resolvedAction,
    });
  };
}

export const toast = {
  success: notify('success'),
  info: notify('info'),
  warning: notify('warning'),
  error: notify('error'),
  dismiss: sonner.dismiss,
};
